using System.IO.Compression;
using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Web;

namespace SignMy2257.IntegrationTests;

/// <summary>Closing a company and restoring it.</summary>
public sealed partial class SubmissionTests
{
    private sealed record Closing(Setup Setup, Guid Org)
    {
        public string Page => $"/companies/{Org}/close";
        public string Zip => $"/companies/{Org}/closure.zip";
    }

    private async Task<Closing> ClosableAsync()
    {
        var setup = await SubmittedAsync();
        return new(setup, await DatabaseAsync(db => db.ProducerOrgs.Select(o => o.Id).SingleAsync()));
    }

    private static Task<HttpResponseMessage> PrepareClosureAsync(Closing closing) =>
        closing.Setup.Owner.SubmitAsync(closing.Page, "prepare-closure", []);

    private static async Task<byte[]> DownloadZipAsync(Closing closing)
    {
        var response = await closing.Setup.Owner.GetAsync(closing.Zip);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync();
    }

    private static async Task<string> ConfirmClosureAsync(Closing closing, string? code = null)
    {
        var challenge = await ChallengeAsync(closing.Setup.Owner, closing.Page);
        var response = await closing.Setup.Owner.SubmitAsync(closing.Page, "confirm-closure",
            new() { ["Confirm.Code"] = code ?? challenge.Code, ["Confirm.Ticket"] = challenge.Ticket });
        return response.StatusCode == HttpStatusCode.Found
            ? response.Location().OriginalString
            : await response.Content.ReadAsStringAsync();
    }

    private async Task<Closing> ClosedAsync()
    {
        var closing = await ClosableAsync();
        await PrepareClosureAsync(closing);
        await DownloadZipAsync(closing);
        (await ConfirmClosureAsync(closing)).Should().Contain("companies?closed=true");
        return closing;
    }

    private string ClosureFolder(Closing closing) =>
        Path.Combine(_app.Volume.DataPath, "closures", closing.Org.ToString("D"));

    private Task<Infrastructure.Companies.Result> RestoreAsync(Guid org) =>
        ServiceAsync<ClosureService, Infrastructure.Companies.Result>(s => s.RestoreAsync(org, CancellationToken.None));

    private Task PurgeAsync() => ServiceAsync<ClosureService, bool>(async s =>
    {
        await s.PurgeAsync(CancellationToken.None);
        return true;
    });

    private Task<CompanyClosure?> ClosureAsync() => DatabaseAsync(db => db.CompanyClosures.AsNoTracking().SingleOrDefaultAsync());

    private async Task<CompanyClosure> ExistingClosureAsync() =>
        await ClosureAsync() ?? throw new InvalidOperationException("No closure was prepared.");

    [Fact]
    public async Task Close_Prepare_WritesEncryptedFilesAndAZipOfTheRecords()
    {
        var closing = await ClosableAsync();

        (await PrepareClosureAsync(closing)).StatusCode.Should().Be(HttpStatusCode.Found);
        var zip = await DownloadZipAsync(closing);

        var files = Directory.GetFiles(ClosureFolder(closing));
        files.Select(Path.GetFileName).Should().BeEquivalentTo("records.zip.bin", "restore.sql.bin");
        foreach (var file in files)
        {
            var stored = Encoding.Latin1.GetString(await File.ReadAllBytesAsync(file));
            stored.Should().StartWith("SM1").And.NotContain("INSERT INTO").And.NotContain("productions/");
        }

        using var archive = new ZipArchive(new MemoryStream(zip));
        var record = await LatestAsync();
        archive.Entries.Select(e => e.FullName).Should().BeEquivalentTo(
            "index.html",
            $"productions/{closing.Setup.Production}/index.html",
            $"productions/{closing.Setup.Production}/records/{record.ParticipationId}/v1.pdf");
        // The ZIP always holds the index; the test fails if not.
        using var index = new StreamReader(archive.GetEntry("index.html")!.Open());
        (await index.ReadToEndAsync()).Should().Contain("Signed Title")
            .And.Contain($"productions/{closing.Setup.Production}/index.html");
        (await ExistingClosureAsync()).DownloadedUtc.Should().NotBeNull();
        (await DatabaseAsync(db => db.AuditEvents.Select(e => e.Action).ToListAsync()))
            .Should().Contain("company.closure-requested").And.Contain("company.downloaded").And.Contain("pdf.downloaded");
    }

    [Fact]
    public async Task Close_Pending_MakesTheCompanyReadOnlyUntilCancelled()
    {
        var closing = await ClosableAsync();
        var setup = closing.Setup;
        var other = await SecondPerformerAsync(setup);
        var record = await RecordPathAsync(setup);
        await PrepareClosureAsync(closing);

        (await HtmlAsync(_app.NewBrowser(), other)).Should().NotContain("Signed Title");
        var create = await setup.Owner.SubmitAsync($"/companies/{closing.Org}/productions/new", "production", new()
        {
            ["Input.Title"] = "Second Title",
            ["Input.OriginalDate"] = DateTime.UtcNow.ToString("yyyy-MM-dd"),
            ["Input.Location"] = "Springfield Studio",
        });
        (await create.Content.ReadAsStringAsync()).Should().Contain("being closed");
        var page = await HtmlAsync(setup.Owner, $"/productions/{setup.Production}");
        page.Should().Contain("read-only").And.NotContain("Archive production").And.NotContain(">Save</button>");
        (await HtmlAsync(setup.Owner, setup.Performers)).Should().NotContain("invite-performer");
        (await setup.Owner.GetAsync(ProductionDeletion(setup))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await HtmlAsync(setup.Owner, $"/companies/{closing.Org}")).Should().Contain("read-only").And.NotContain(">Save</button>");
        var invite = await setup.Owner.SubmitAsync($"/companies/{closing.Org}/members", "invite",
            new() { ["Invite.Email"] = "new@example.com", ["Invite.Role"] = "Member" });
        (await invite.Content.ReadAsStringAsync()).Should().Contain("being closed");
        (await setup.Owner.GetAsync(record)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await DatabaseAsync(db => db.Productions.CountAsync())).Should().Be(1);

        await setup.Owner.SubmitAsync(closing.Page, "cancel-closure", []);

        (await ClosureAsync()).Should().BeNull();
        Directory.Exists(ClosureFolder(closing)).Should().BeFalse();
        (await HtmlAsync(_app.NewBrowser(), other)).Should().Contain("Signed Title");
        (await HtmlAsync(setup.Owner, $"/productions/{setup.Production}")).Should().Contain("Archive production");
    }

    [Fact]
    public async Task Close_ConfirmWithoutDownloadOrCode_RemovesNothing()
    {
        var closing = await ClosableAsync();
        await PrepareClosureAsync(closing);

        (await HtmlAsync(closing.Setup.Owner, closing.Page)).Should().NotContain("confirm-closure");
        var early = await ServiceAsync<ClosureService, Infrastructure.Companies.Result>(async s => await s.ConfirmAsync(
            (await ExistingClosureAsync()).RequestedByUserId, closing.Org, CancellationToken.None));
        early.Errors.Should().ContainSingle().Which.Message.Should().Contain("Download");
        await DownloadZipAsync(closing);
        (await ConfirmClosureAsync(closing, "AAAAAA")).Should().Contain("That is not the code");

        (await RowsAsync())[0].Should().Be(1);
        StoredFiles().Should().NotBeEmpty();
    }

    [Fact]
    public async Task Close_Confirmed_RemovesTheRecordsAndKeepsOnlyTheClosureFiles()
    {
        var closing = await ClosedAsync();

        (await RowsAsync()).Should().OnlyContain(count => count == 0);
        (await DatabaseAsync(async db => new[]
        {
            await db.ProducerOrgs.CountAsync(), await db.OrgMembers.CountAsync(), await db.ProductionProducers.CountAsync(),
        })).Should().OnlyContain(count => count == 0);
        StoredFiles().Should().BeEmpty();
        Directory.GetFiles(ClosureFolder(closing)).Should().HaveCount(2);
        var closure = await ClosureAsync();
        // The assertion above found a closure.
        closure!.ConfirmedUtc.Should().NotBeNull();
        closure.ExpiresUtc.Should().BeCloseTo(DateTime.UtcNow.AddDays(365), TimeSpan.FromMinutes(5));
        (await closing.Setup.Owner.GetAsync(closing.Zip)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await closing.Setup.Owner.GetAsync(closing.Page)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await HtmlAsync(closing.Setup.Owner, "/companies?closed=true")).Should().Contain("was closed");
    }

    [Fact]
    public async Task Close_ByAMemberOrOutsider_IsNotFound()
    {
        var closing = await ClosableAsync();
        await AddMemberAsync("member@example.com", OrgRole.Member);
        await PrepareClosureAsync(closing);
        var member = _app.NewBrowser();
        await member.LoginAsync("member@example.com");

        (await member.GetAsync(closing.Page)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await member.GetAsync(closing.Zip)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _app.NewBrowser().GetAsync(closing.Zip)).StatusCode.Should().Be(HttpStatusCode.Found);
        (await HtmlAsync(member, $"/companies/{closing.Org}")).Should().NotContain("/close");
    }

    [Fact]
    public async Task Close_RecordsChangedAfterwards_RefusesToConfirm()
    {
        var closing = await ClosableAsync();
        await PrepareClosureAsync(closing);
        await DownloadZipAsync(closing);
        await DatabaseAsync(db => db.Productions.ExecuteUpdateAsync(s => s.SetProperty(p => p.Title, "Changed")));

        (await ConfirmClosureAsync(closing)).Should().Contain("Records changed");

        (await RowsAsync())[0].Should().Be(1);
    }

    [Fact]
    public async Task Close_DamagedFile_RefusesToConfirm()
    {
        var closing = await ClosableAsync();
        await PrepareClosureAsync(closing);
        await DownloadZipAsync(closing);
        var path = Path.Combine(ClosureFolder(closing), "records.zip.bin");
        var bytes = await File.ReadAllBytesAsync(path);
        await File.WriteAllBytesAsync(path, bytes[..^1]);

        (await ConfirmClosureAsync(closing)).Should().Contain("cannot be read");

        (await RowsAsync())[0].Should().Be(1);
    }

    [Fact]
    public async Task Restore_ClosedCompany_BringsBackRecordsAndPdfs()
    {
        var setup = await SubmittedAsync();
        var org = await DatabaseAsync(db => db.ProducerOrgs.Select(o => o.Id).SingleAsync());
        var closing = new Closing(setup, org);
        await DatabaseAsync(db => db.ProducerOrgs.ExecuteUpdateAsync(
            s => s.SetProperty(o => o.LegalName, "O'Brien {0}; DROP TABLE x --")));
        var other = await SecondPerformerAsync(setup);
        var record = await RecordPathAsync(setup);
        var pdf = await (await setup.Owner.GetAsync($"{record}/pdf")).Content.ReadAsByteArrayAsync();
        var before = await RowsAsync();
        var submission = await LatestAsync();
        await PrepareClosureAsync(closing);
        await DownloadZipAsync(closing);
        await ConfirmClosureAsync(closing);
        var listed = await ServiceAsync<ClosureService, IReadOnlyList<ClosedCompany>>(
            s => s.ClosedAsync(CancellationToken.None));

        var result = await RestoreAsync(org);

        listed.Should().ContainSingle().Which.Company.Should().Be("O'Brien {0}; DROP TABLE x --");
        result.Outcome.Should().Be(Outcome.Ok, string.Join(" ", result.Errors.Select(e => e.Message)));
        var after = await RowsAsync();
        // Productions, participations, submissions, and PDFs return; unused links and separate images do not.
        new[] { after[0], after[1], after[3], after[5] }.Should().Equal(before[0], before[1], before[3], before[5]);
        new[] { after[4], after[6], after[7] }.Should().Equal(0, 0, 0);
        (await LatestAsync()).Should().BeEquivalentTo(submission);
        (await (await setup.Owner.GetAsync($"{record}/pdf")).Content.ReadAsByteArrayAsync()).Should().Equal(pdf);
        (await setup.Owner.GetAsync(record)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await HtmlAsync(_app.NewBrowser(), other)).Should().NotContain("Signed Title");
        (await DatabaseAsync(db => db.OrgMembers.CountAsync(m => m.Role == OrgRole.Owner))).Should().Be(1);
        (await ClosureAsync()).Should().BeNull();
        Directory.Exists(ClosureFolder(closing)).Should().BeFalse();
        StoredFiles().Should().ContainSingle();
    }

    [Fact]
    public async Task Restore_PdfNotMatchingItsHash_ChangesNothing()
    {
        var closing = await ClosableAsync();
        await DatabaseAsync(db => db.GeneratedPdfs.ExecuteUpdateAsync(s => s.SetProperty(p => p.Sha256, new string('0', 64))));
        await PrepareClosureAsync(closing);
        await DownloadZipAsync(closing);
        await ConfirmClosureAsync(closing);

        var result = await RestoreAsync(closing.Org);

        result.Errors.Should().ContainSingle().Which.Message.Should().Contain("does not match");
        (await DatabaseAsync(db => db.ProducerOrgs.CountAsync())).Should().Be(0);
        (await RowsAsync()).Should().OnlyContain(count => count == 0);
        StoredFiles().Should().BeEmpty();
        Directory.GetFiles(ClosureFolder(closing)).Should().HaveCount(2);
    }

    [Fact]
    public async Task Restore_ExistingOrUnknownCompany_IsRefused()
    {
        var closing = await ClosableAsync();
        await PrepareClosureAsync(closing);

        (await RestoreAsync(closing.Org)).Errors.Should().ContainSingle().Which.Message.Should().Contain("exists");
        (await RestoreAsync(Guid.NewGuid())).Errors.Should().ContainSingle().Which.Message.Should().Contain("no closure files");
    }

    [Fact]
    public async Task Purge_ClosedCompany_DeletesTheFilesOnlyWhenTheirTimeIsUp()
    {
        var closing = await ClosedAsync();
        var expires = (await ExistingClosureAsync()).ExpiresUtc;

        _app.Clock.Now = expires.AddMinutes(-1);
        await PurgeAsync();
        Directory.GetFiles(ClosureFolder(closing)).Should().HaveCount(2);
        _app.Clock.Now = expires;
        await PurgeAsync();

        Directory.Exists(ClosureFolder(closing)).Should().BeFalse();
        (await ClosureAsync()).Should().BeNull();
    }

    [Fact]
    public async Task Close_OverdueProduction_KeepsTheFilesThirtyDaysFromConfirmation()
    {
        var closing = await ClosableAsync();
        var longAgo = DateTime.UtcNow.AddDays(-500);
        await DatabaseAsync(db => db.Productions.ExecuteUpdateAsync(s => s.SetProperty(p => p.LastUpdateUtc, longAgo)));
        await PrepareClosureAsync(closing);
        await DownloadZipAsync(closing);
        // Confirmed some days after the files were made.
        var confirmed = DateTimeOffset.UtcNow.AddDays(10);
        _app.Clock.Now = confirmed;
        var page = await HtmlAsync(closing.Setup.Owner, closing.Page);
        await ConfirmClosureAsync(closing);

        page.Should().Contain($"{confirmed.AddDays(30):yyyy-MM-dd}");
        (await ExistingClosureAsync()).ExpiresUtc.Should().Be(confirmed.UtcDateTime.AddDays(30));
        _app.Clock.Now = confirmed.AddDays(30).AddMinutes(-1);
        await PurgeAsync();
        Directory.GetFiles(ClosureFolder(closing)).Should().HaveCount(2);
        _app.Clock.Now = confirmed.AddDays(30);
        await PurgeAsync();
        Directory.Exists(ClosureFolder(closing)).Should().BeFalse();
    }

    [Fact]
    public async Task Purge_InterruptedPreparation_LeavesTheCompanyUsable()
    {
        var closing = await ClosableAsync();
        await PrepareClosureAsync(closing);
        await DatabaseAsync(db => db.CompanyClosures.ExecuteUpdateAsync(
            s => s.SetProperty(c => c.ReadyUtc, (DateTime?)null)));
        _app.Clock.Now = DateTimeOffset.UtcNow.AddHours(2);

        await PurgeAsync();

        (await ClosureAsync()).Should().BeNull();
        (await RowsAsync())[0].Should().Be(1);
    }

    [Fact]
    public async Task Close_AFileMissing_LeavesNoClosureBehind()
    {
        var closing = await ClosableAsync();
        var pdf = await DatabaseAsync(db => db.GeneratedPdfs.Select(p => p.FileId).SingleAsync());
        File.Delete(StoredFiles().Single(f => f.Contains(pdf.ToString("D"))));

        var response = await PrepareClosureAsync(closing);

        (await response.Content.ReadAsStringAsync()).Should().Contain("was not marked for closure");
        (await ClosureAsync()).Should().BeNull();
        Directory.Exists(ClosureFolder(closing)).Should().BeFalse();
    }

    [Fact]
    public async Task Maintenance_RestoreCommand_ReportsTheResult()
    {
        var closing = await ClosedAsync();
        var output = new StringWriter();
        var error = new StringWriter();

        var listed = await Maintenance.RunAsync(_app.Services, CommandLine.Parse(["--list-closures"]), output, error);
        var restored = await Maintenance.RunAsync(
            _app.Services, CommandLine.Parse([$"--restore-company={closing.Org}"]), output, error);
        var again = await Maintenance.RunAsync(
            _app.Services, CommandLine.Parse(["--restore-company", closing.Org.ToString()]), output, error);

        new[] { listed, restored, again }.Should().Equal(0, 0, 1);
        output.ToString().Should().Contain(closing.Org.ToString("D")).And.Contain("Restored company");
        error.ToString().Should().Contain("exists");
    }
}
