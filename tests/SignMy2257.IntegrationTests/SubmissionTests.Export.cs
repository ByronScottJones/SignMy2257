using System.IO.Compression;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace SignMy2257.IntegrationTests;

/// <summary>The ZIP download of a production's records.</summary>
public sealed partial class SubmissionTests
{
    private static async Task<Dictionary<string, byte[]>> ZipAsync(Setup setup)
    {
        var response = await setup.Owner.GetAsync($"/productions/{setup.Production}/records.zip");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.MediaType().Should().Be("application/zip");
        // A download names its file; the test fails if not.
        response.Content.Headers.ContentDisposition!.FileName.Should()
            .MatchRegex($"^{setup.Production}_[0-9]{{8}}T[0-9]{{9}}Z\\.zip$");
        // The test fails if the header is missing.
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        using var archive = new ZipArchive(await response.Content.ReadAsStreamAsync(), ZipArchiveMode.Read);
        return archive.Entries.ToDictionary(entry => entry.FullName, entry =>
        {
            using var content = new MemoryStream();
            using var stream = entry.Open();
            stream.CopyTo(content);
            return content.ToArray();
        });
    }

    private static string IndexOf(Dictionary<string, byte[]> zip) =>
        WebUtility.HtmlDecode(System.Text.Encoding.UTF8.GetString(zip["index.html"]));

    [Fact]
    public async Task Download_SubmittedProduction_HoldsTheIndexAndThePdfOnly()
    {
        var setup = await SubmittedAsync();
        var record = await RecordPathAsync(setup);
        var submission = await LatestAsync();

        var zip = await ZipAsync(setup);

        var path = $"records/{submission.ParticipationId:D}/v1.pdf";
        zip.Keys.Should().BeEquivalentTo("index.html", path);
        zip[path].Should().Equal(await (await setup.Owner.GetAsync($"{record}/pdf")).Content.ReadAsByteArrayAsync());
        IndexOf(zip).Should().Contain($"href=\"{path}\"").And.Contain("Signed Title").And.Contain("SIG-7")
            .And.Contain("Springfield Studio").And.Contain("Example Studios").And.Contain("Performer One")
            .And.Contain("Łukasz-Жанна").And.Contain("Not yet reviewed").And.NotContain("<img");
    }

    [Fact]
    public async Task Download_AfterResubmission_ListsEveryVersionWithItsStatus()
    {
        var (setup, record, submission) = await ReviewableAsync();
        var link = LinkIn(await RejectAsync(setup, record, submission.Id));
        var again = setup with { Link = link, Performer = _app.NewBrowser() };
        foreach (var kind in new[] { "IdFront", "Face" })
        {
            await again.Performer.SubmitFilesAsync($"{link}/photos/{kind}", "upload", [], ("photo", TestImages.Jpeg(1200, 800)));
        }

        (await SubmitAsync(again, await FieldsAsync(again))).StatusCode.Should().Be(HttpStatusCode.Found);

        var zip = await ZipAsync(setup);

        var folder = $"records/{submission.ParticipationId:D}";
        zip.Keys.Should().BeEquivalentTo("index.html", $"{folder}/v1.pdf", $"{folder}/v2.pdf");
        var rows = Regex.Matches(IndexOf(zip), "<tr><td>.*?</tr>").Select(m => m.Value).ToList();
        rows.Should().HaveCount(2);
        rows[0].Should().Contain("<td>1</td>").And.Contain("Rejected ").And.Contain("v1.pdf");
        rows[1].Should().Contain("<td>2</td>").And.Contain("Not yet reviewed").And.Contain("v2.pdf");
    }

    [Fact]
    public async Task Download_NothingSubmitted_SaysSo()
    {
        var setup = await PrepareAsync();

        var zip = await ZipAsync(setup);

        zip.Keys.Should().BeEquivalentTo("index.html");
        IndexOf(zip).Should().Contain("no completed forms");
    }

    [Fact]
    public async Task Download_TextWithMarkup_IsShownAsText()
    {
        var setup = await SubmittedAsync();
        await setup.Owner.SubmitAsync($"/productions/{setup.Production}", "production", new()
        {
            ["Input.Title"] = "<script>alert(1)</script>",
            ["Input.OriginalDate"] = DateTime.UtcNow.ToString("yyyy-MM-dd"),
            ["Input.Location"] = "A & B",
        });

        var html = System.Text.Encoding.UTF8.GetString((await ZipAsync(setup))["index.html"]);

        html.Should().Contain("&lt;script&gt;").And.Contain("A &amp; B").And.NotContain("<script>");
    }

    [Fact]
    public async Task Download_IsAuditedAndLeavesTheDeletionDate()
    {
        var setup = await SubmittedAsync();
        var updated = DateTime.UtcNow.AddDays(-10);
        await DatabaseAsync(db => db.Productions.ExecuteUpdateAsync(s => s.SetProperty(p => p.LastUpdateUtc, updated)));

        await ZipAsync(setup);

        (await DatabaseAsync(db => db.Productions.Select(p => p.LastUpdateUtc).SingleAsync()))
            .Should().BeCloseTo(updated, TimeSpan.FromSeconds(1));
        (await DatabaseAsync(db => db.AuditEvents.Select(e => e.Action).ToListAsync()))
            .Should().Contain("production.downloaded").And.Contain("pdf.downloaded");
        (await (await setup.Owner.GetAsync($"/productions/{setup.Production}")).Content.ReadAsStringAsync())
            .Should().Contain($"/productions/{setup.Production}/records.zip");
    }

    [Fact]
    public async Task Download_WithoutAccess_IsRefused()
    {
        var setup = await SubmittedAsync();
        var path = $"/productions/{setup.Production}/records.zip";
        var stranger = _app.NewBrowser();
        await stranger.SignUpAsync(_app, "stranger@example.com");

        var signedOut = await _app.NewBrowser().GetAsync(path);

        signedOut.StatusCode.Should().Be(HttpStatusCode.Found);
        signedOut.Location().OriginalString.Should().Contain("/account/login");
        (await stranger.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
