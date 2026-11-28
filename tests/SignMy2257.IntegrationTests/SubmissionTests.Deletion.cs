using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Persistence;

namespace SignMy2257.IntegrationTests;

/// <summary>Deleting a performer's record or an archived production on request.</summary>
public sealed partial class SubmissionTests
{
    private static string ProductionDeletion(Setup setup) => $"/productions/{setup.Production}/delete";

    private async Task<string> RecordDeletionAsync(Setup setup, string label = "Performer One")
    {
        var html = await HtmlAsync(setup.Owner, setup.Performers);
        return "/" + Regex.Match(html, $"href=\"([^\"]+/delete)\" aria-label=\"Delete {label} and").Groups[1].Value;
    }

    private static Task ArchiveAsync(Setup setup) =>
        setup.Owner.SubmitAsync($"/productions/{setup.Production}", "archive", []);

    private static async Task<(string Code, string Ticket)> ChallengeAsync(Browser browser, string path)
    {
        var html = await HtmlAsync(browser, path);
        return (Regex.Match(html, "id=\"deletion-code\">([A-Z0-9]{6})<").Groups[1].Value,
            WebUtility.HtmlDecode(Regex.Match(html, "name=\"Confirm.Ticket\" value=\"([^\"]+)\"").Groups[1].Value));
    }

    private static Task<HttpResponseMessage> DeleteAsync(Browser browser, string path, string code, string ticket) =>
        browser.SubmitAsync(path, "delete", new() { ["Confirm.Code"] = code, ["Confirm.Ticket"] = ticket });

    private static async Task<HttpResponseMessage> ConfirmAsync(Browser browser, string path)
    {
        var (code, ticket) = await ChallengeAsync(browser, path);
        return await DeleteAsync(browser, path, code, ticket);
    }

    private Task<int[]> RowsAsync() => DatabaseAsync(async db => new[]
    {
        await db.Productions.CountAsync(), await db.Participations.CountAsync(), await db.Invitations.CountAsync(),
        await db.Submissions.CountAsync(), await db.Documents.CountAsync(), await db.GeneratedPdfs.CountAsync(),
        await db.StagedImages.CountAsync(), await db.StagedDetails.CountAsync(),
    });

    /// <summary>A second performer on the same production with a photo and details not yet signed.</summary>
    private async Task<string> SecondPerformerAsync(Setup setup)
    {
        var response = await setup.Owner.SubmitAsync(
            setup.Performers, "invite-performer", new() { ["Invite.Label"] = "Performer Two" });
        var link = LinkIn(await response.Content.ReadAsStringAsync());
        var performer = _app.NewBrowser();
        await performer.SubmitFilesAsync($"{link}/photos/Face", "upload", [], ("photo", TestImages.Jpeg(1200, 800)));
        await performer.SubmitAsync($"{link}/details", "performer", InvitationTests.PerformerFields());
        return link;
    }

    [Fact]
    public async Task Delete_ArchivedProduction_RemovesItsRowsAndFilesAndKeepsTheAudit()
    {
        var setup = await SubmittedAsync();
        await SecondPerformerAsync(setup);
        var record = await RecordPathAsync(setup);
        var submission = await LatestAsync();
        await ArchiveAsync(setup);
        (await RowsAsync()).Should().OnlyContain(count => count > 0);

        var response = await ConfirmAsync(setup.Owner, ProductionDeletion(setup));

        response.StatusCode.Should().Be(HttpStatusCode.Found);
        response.Headers.Location!.OriginalString.Should().Contain("/productions?deleted=true");
        (await RowsAsync()).Should().OnlyContain(count => count == 0);
        StoredFiles().Should().BeEmpty();
        (await DatabaseAsync(db => db.ProducerOrgs.CountAsync())).Should().Be(1);
        (await setup.Owner.GetAsync(record)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _app.NewBrowser().GetAsync($"/record/{submission.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var audit = await DatabaseAsync(db => db.AuditEvents.Select(e => e.Action).ToListAsync());
        audit.Should().Contain("production.deleted").And.Contain("participation.deleted")
            .And.Contain("submission.deleted").And.Contain("submission.created");
    }

    [Fact]
    public async Task Delete_OnePerformer_LeavesTheOthersAndTheDeletionDate()
    {
        var setup = await SubmittedAsync();
        var other = await SecondPerformerAsync(setup);
        var updated = DateTime.UtcNow.AddDays(-10);
        await DatabaseAsync(db => db.Productions.ExecuteUpdateAsync(s => s.SetProperty(p => p.LastUpdateUtc, updated)));
        var path = await RecordDeletionAsync(setup);

        var html = await HtmlAsync(setup.Owner, path);
        var response = await ConfirmAsync(setup.Owner, path);

        html.Should().Contain("Performer One").And.Contain("1 completed form").And.Contain("records.zip")
            .And.Contain("cannot be undone");
        response.StatusCode.Should().Be(HttpStatusCode.Found);
        (await RowsAsync()).Should().Equal(1, 1, 1, 0, 0, 0, 1, 1);
        StoredFiles().Should().HaveCount(1);
        (await _app.NewBrowser().GetAsync(other)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await DatabaseAsync(db => db.Productions.Select(p => p.LastUpdateUtc).SingleAsync()))
            .Should().BeCloseTo(updated, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Delete_ProductionNotArchived_IsRefused()
    {
        var setup = await SubmittedAsync();
        var before = await RowsAsync();

        var html = await HtmlAsync(setup.Owner, ProductionDeletion(setup));
        await using var scope = _app.Services.CreateAsyncScope();
        var user = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Select(u => u.Id).SingleAsync();
        var result = await scope.ServiceProvider.GetRequiredService<Infrastructure.Productions.DeletionService>()
            .DeleteAsync(user, Guid.Parse(setup.Production), null, false, CancellationToken.None);

        html.Should().Contain("Archive the production before deleting it").And.NotContain("deletion-code");
        result.Outcome.Should().Be(Infrastructure.Companies.Outcome.Invalid);
        (await RowsAsync()).Should().Equal(before);
    }

    [Theory]
    [InlineData("WRONG2", "not the code")]
    [InlineData("", "not the code")]
    public async Task Delete_WrongCode_DeletesNothingAndKeepsTheCode(string entry, string message)
    {
        var setup = await SubmittedAsync();
        var path = await RecordDeletionAsync(setup);
        var (code, ticket) = await ChallengeAsync(setup.Owner, path);
        var before = await RowsAsync();

        var html = await (await DeleteAsync(setup.Owner, path, entry, ticket)).Content.ReadAsStringAsync();

        html.Should().Contain(message).And.Contain($">{code}<");
        (await RowsAsync()).Should().Equal(before);
    }

    [Fact]
    public async Task Delete_TicketForSomethingElseOrAltered_IsRefused()
    {
        var setup = await SubmittedAsync();
        await SecondPerformerAsync(setup);
        var path = await RecordDeletionAsync(setup);
        var (code, ticket) = await ChallengeAsync(setup.Owner, await RecordDeletionAsync(setup, "Performer Two"));
        var before = await RowsAsync();

        foreach (var sent in new[] { ticket, ticket + "x", "" })
        {
            var html = await (await DeleteAsync(setup.Owner, path, code, sent)).Content.ReadAsStringAsync();
            html.Should().Contain("has expired");
        }

        (await RowsAsync()).Should().Equal(before);
    }

    [Fact]
    public async Task Delete_ByAMemberOrStranger_IsNotFound()
    {
        var setup = await SubmittedAsync();
        var path = await RecordDeletionAsync(setup);
        var member = _app.NewBrowser();
        await member.SignUpAsync(_app, "member@example.com");
        await DatabaseAsync(async db =>
        {
            db.OrgMembers.Add(new OrgMember
            {
                OrgId = await db.ProducerOrgs.Select(o => o.Id).SingleAsync(),
                UserId = await db.Users.Where(u => u.Email == "member@example.com").Select(u => u.Id).SingleAsync(),
                Role = OrgRole.Member,
            });
            return await db.SaveChangesAsync();
        });
        var stranger = _app.NewBrowser();
        await stranger.SignUpAsync(_app, "stranger@example.com");
        await ArchiveAsync(setup);

        foreach (var browser in new[] { member, stranger })
        {
            (await browser.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await browser.GetAsync(ProductionDeletion(setup))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        (await HtmlAsync(member, setup.Performers)).Should().Contain("View record").And.NotContain("/delete");
        (await HtmlAsync(member, $"/productions/{setup.Production}")).Should().NotContain("/delete");
        (await _app.NewBrowser().GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Found);
        (await RowsAsync())[1].Should().Be(1);
    }

    [Fact]
    public async Task Delete_ByAnAdministrator_ShowsNoPerformerDataAndDeletes()
    {
        var setup = await SubmittedAsync();
        var participation = (await LatestAsync()).ParticipationId;
        var admin = _app.NewBrowser();
        await admin.SignUpAsync(_app, TestApp.AdminEmail);
        var security = await HtmlAsync(admin, "/profile/security");
        var key = Regex.Match(security, "id=\"authenticator-key\">([A-Z2-7]+)<").Groups[1].Value;
        await admin.SubmitAsync("/profile/security", "enable-2fa", new() { ["Enable.Code"] = AccountTests.Totp(key) });
        admin = _app.NewBrowser();
        await admin.LoginAsync(TestApp.AdminEmail);
        await admin.SubmitAsync("/account/login-2fa", "second-factor", new() { ["Input.Code"] = AccountTests.Totp(key) });
        var production = $"/admin/productions/{setup.Production}";
        var path = $"{production}/performers/{participation}/delete";

        var pages = await HtmlAsync(admin, "/admin/productions") + await HtmlAsync(admin, production)
            + await HtmlAsync(admin, path);
        var refused = await setup.Owner.GetAsync(path);
        var response = await ConfirmAsync(admin, path);
        await ArchiveAsync(setup);
        var whole = await ConfirmAsync(admin, $"{production}/delete");

        pages.Should().Contain("Signed Title").And.Contain("Example Studios").And.Contain(participation.ToString())
            .And.NotContain("Performer One").And.NotContain("Łukasz").And.NotContain("records.zip");
        refused.Headers.Location!.OriginalString.Should().Contain("/account/denied");
        response.StatusCode.Should().Be(HttpStatusCode.Found);
        whole.StatusCode.Should().Be(HttpStatusCode.Found);
        (await RowsAsync()).Should().OnlyContain(count => count == 0);
        StoredFiles().Should().BeEmpty();
    }

    [Fact]
    public async Task Delete_DatabaseSaveFails_KeepsTheFiles()
    {
        var setup = await SubmittedAsync();
        var participation = (await LatestAsync()).ParticipationId;
        var before = StoredFiles();
        await DatabaseAsync(db => db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER refuse BEFORE DELETE ON Participations BEGIN SELECT RAISE(ABORT, 'refused'); END"));
        await using var scope = _app.Services.CreateAsyncScope();
        var user = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Select(u => u.Id).SingleAsync();

        var delete = () => scope.ServiceProvider.GetRequiredService<Infrastructure.Productions.DeletionService>()
            .DeleteAsync(user, Guid.Parse(setup.Production), participation, false, CancellationToken.None);

        await delete.Should().ThrowAsync<DbUpdateException>();
        StoredFiles().Should().BeEquivalentTo(before);
    }
}
