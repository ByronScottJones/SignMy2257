using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Productions;

namespace SignMy2257.IntegrationTests;

/// <summary>Reviewing the record before signing it, and the performer's addendum.</summary>
public sealed partial class SubmissionTests
{
    private const string Addendum = "First line of my addendum.\r\n\r\nThird line, with <b>markup</b> & Ünïcode.";

    private static async Task<string> PageAsync(Browser browser, string path) =>
        WebUtility.HtmlDecode(await (await browser.GetAsync(path)).Content.ReadAsStringAsync());

    private async Task<Setup> EnteredAsync()
    {
        var setup = await PrepareAsync();
        var response = await setup.Performer.SubmitAsync($"{setup.Link}/details", "performer", await FieldsAsync(setup));
        response.StatusCode.Should().Be(HttpStatusCode.Found);
        response.Headers.Location!.OriginalString.Should().EndWith("/review");
        return setup;
    }

    /// <summary>Signing fields holding the version of the review page as it is now.</summary>
    private static async Task<Dictionary<string, string>> OpenedAsync(Setup setup)
    {
        var fields = await FieldsAsync(setup);
        fields["Input.Reviewed"] = await Signing.VersionAsync(setup.Performer, setup.Link);
        return fields;
    }

    [Fact]
    public async Task Review_BeforeSigning_ShowsTheWholeRecordAndStoresNoRecord()
    {
        var setup = await EnteredAsync();

        var html = await PageAsync(setup.Performer, $"{setup.Link}/review");

        foreach (var expected in new[]
        {
            RecordContent.Title, "Example Studios", "742 Distinctive Lane", "Signed Title", "SIG-7", "Quinn",
            "Łukasz-Жанна", "1990-05-01", "X1234567", "30 days after I submit", "I am at least 18 years old",
            "Statement version:", "Signed by Alex Quinn Łukasz-Жанна", "ID front", "Face with ID",
            "photos/IdFront/image", "photos/Face/image",
        })
        {
            html.Should().Contain(expected);
        }

        // The addendum comes before the signature area, as everything shown does.
        html.IndexOf("name=\"Input.Addendum\"", StringComparison.Ordinal).Should()
            .BeInRange(1, html.IndexOf("data-signature", StringComparison.Ordinal));
        html.Should().NotContain("ID back");
        (await DatabaseAsync(db => db.Submissions.CountAsync())).Should().Be(0);
        (await DatabaseAsync(db => db.GeneratedPdfs.CountAsync())).Should().Be(0);
        StoredFiles().Should().HaveCount(2);
        (await DatabaseAsync(db => db.StagedDetails.Select(d => d.DataProtected).SingleAsync()))
            .Should().NotContain("X1234567").And.NotContain("Quinn");
    }

    [Fact]
    public async Task Review_PdfHoldsWhatWasShown()
    {
        var setup = await EnteredAsync();
        var preview = await PageAsync(setup.Performer, $"{setup.Link}/review");
        var fields = await OpenedAsync(setup);
        fields["Input.Addendum"] = Addendum;

        var response = await setup.Performer.SubmitAsync($"{setup.Link}/review", "sign", fields);

        response.StatusCode.Should().Be(HttpStatusCode.Found);
        var receipt = new Uri(new Uri("https://localhost/"), response.Headers.Location!).AbsolutePath;
        var (_, text) = Read(await (await setup.Performer.GetAsync($"{receipt}/pdf")).Content.ReadAsByteArrayAsync());
        static string Flat(string value) => Regex.Replace(value, @"\s+", "");
        // Every heading, label, value, and statement in the preview is in the PDF, in the same order.
        var article = Regex.Match(preview, "<article.*?</h2>(.*?)<div class=\"addendum\"", RegexOptions.Singleline).Groups[1].Value;
        var shown = Regex.Matches(article, "<(h3|dt|span|p)[^>]*>([^<]+)</").Select(m => Flat(m.Groups[2].Value)).ToList();
        shown.Should().HaveCountGreaterThan(40);
        // A paragraph may cross a page, so the page footers are taken out first.
        var flat = Regex.Replace(Flat(text), @"Record[0-9a-f-]{36}|Page\d+of\d+", "");
        var at = 0;
        foreach (var part in shown)
        {
            var found = flat.IndexOf(part, at, StringComparison.Ordinal);
            found.Should().BeGreaterThanOrEqualTo(0, "\"{0}\" was shown before signing", part);
            at = found + part.Length;
        }

        flat.Should().Contain(Flat(RecordContent.AddendumHeading)).And.Contain(Flat("First line of my addendum."))
            .And.Contain(Flat("Third line, with <b>markup</b> & Ünïcode."));
        flat.IndexOf(Flat(RecordContent.AddendumHeading), StringComparison.Ordinal).Should()
            .BeInRange(at, flat.IndexOf(Flat(RecordContent.SignatureHeading), StringComparison.Ordinal));
        (await DatabaseAsync(db => db.StagedDetails.CountAsync())).Should().Be(0);

        var record = await PageAsync(setup.Owner, await RecordPathAsync(setup));
        record.Should().Contain(RecordContent.AddendumHeading).And.Contain("Third line, with <b>markup</b>");
    }

    [Fact]
    public async Task Submit_WithoutAnAddendum_LeavesTheSectionOut()
    {
        var setup = await SubmittedAsync();
        var path = await RecordPathAsync(setup);

        var (_, text) = Read(await (await setup.Owner.GetAsync($"{path}/pdf")).Content.ReadAsByteArrayAsync());

        text.Should().NotContain("Addendum");
        (await PageAsync(setup.Owner, path)).Should().NotContain(RecordContent.AddendumHeading);
    }

    [Theory]
    [InlineData(2001, "a", "at most 2,000 characters")]
    [InlineData(1, "\u0007", "characters that are not allowed")]
    [InlineData(1, "王", "cannot be printed")]
    public async Task Submit_AddendumInvalid_IsRefusedAndKept(int count, string character, string message)
    {
        var setup = await EnteredAsync();
        var fields = await OpenedAsync(setup);
        fields["Input.Addendum"] = "Kept text " + string.Concat(Enumerable.Repeat(character, count));

        var html = WebUtility.HtmlDecode(await (await setup.Performer.SubmitAsync($"{setup.Link}/review", "sign", fields))
            .Content.ReadAsStringAsync());

        html.Should().Contain(message).And.Contain("Kept text");
        (await DatabaseAsync(db => db.Submissions.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task Submit_AddendumAtTheLimit_IsAccepted()
    {
        var setup = await PrepareAsync();
        var fields = await FieldsAsync(setup);
        // The browser sends each line break as two characters; they count as one.
        fields["Input.Addendum"] = new string('a', 999) + "\r\n" + new string('b', 1000);

        (await SubmitAsync(setup, fields)).StatusCode.Should().Be(HttpStatusCode.Found);
    }

    [Fact]
    public async Task Review_GoingBack_KeepsTheDetailsAndAddendum()
    {
        var setup = await EnteredAsync();
        var response = await setup.Performer.SubmitAsync($"{setup.Link}/review", "sign", new()
        {
            ["Input.GoTo"] = "details",
            ["Input.Addendum"] = "Held while editing.",
        });
        response.Headers.Location!.OriginalString.Should().EndWith("/details");

        var form = await PageAsync(setup.Performer, $"{setup.Link}/details");

        form.Should().Contain("value=\"X1234567\"").And.Contain("value=\"Łukasz-Жанна\"");
        var changed = await FieldsAsync(setup);
        changed["Input.StageName"] = "Changed Stage";
        await setup.Performer.SubmitAsync($"{setup.Link}/details", "performer", changed);
        (await PageAsync(setup.Performer, $"{setup.Link}/review")).Should().Contain("Changed Stage")
            .And.Contain(">Held while editing.</textarea>");
        (await DatabaseAsync(db => db.Submissions.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task Review_DetailsChangedAfterOpening_CannotBeSigned()
    {
        var setup = await EnteredAsync();
        var fields = await OpenedAsync(setup);
        var changed = await FieldsAsync(setup);
        changed["Input.StageName"] = "Changed Stage";
        await setup.Performer.SubmitAsync($"{setup.Link}/details", "performer", changed);

        var html = await (await setup.Performer.SubmitAsync($"{setup.Link}/review", "sign", fields)).Content.ReadAsStringAsync();

        html.Should().Contain("changed since you opened it").And.Contain("Changed Stage");
        (await DatabaseAsync(db => db.Submissions.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task Review_AnotherBrowser_SeesNoEnteredDetails()
    {
        var setup = await EnteredAsync();
        var other = _app.NewBrowser();

        var review = await other.GetAsync($"{setup.Link}/review");

        review.StatusCode.Should().Be(HttpStatusCode.Found);
        review.Headers.Location!.OriginalString.Should().EndWith("/details");
        (await PageAsync(other, $"{setup.Link}/details")).Should().NotContain("X1234567");
    }

    [Fact]
    public async Task Review_MissingPhoto_IsRefusedAtTheFirstStepAndTheEntriesKept()
    {
        var setup = await PrepareAsync();
        var fields = await FieldsAsync(setup);
        fields["Input.IdType"] = nameof(IdType.DriverLicense);

        var response = await setup.Performer.SubmitAsync($"{setup.Link}/details", "performer", fields);

        (await response.Content.ReadAsStringAsync()).Should().Contain("Add a photo of the back of your ID.");
        // Leaving to add the photo loses nothing.
        (await PageAsync(setup.Performer, $"{setup.Link}/details")).Should().Contain("value=\"X1234567\"");
        (await PageAsync(setup.Performer, $"{setup.Link}/review")).Should().Contain("Add a photo of the back of your ID.")
            .And.NotContain("data-signature");
    }

    [Fact]
    public async Task Drafts_NotSignedInTimeOrRevoked_AreRemoved()
    {
        var setup = await EnteredAsync();
        await using (var scope = _app.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<DraftService>().CleanupAsync(default)).Should().Be(0);
        }

        await DatabaseAsync(db => db.StagedDetails.ExecuteUpdateAsync(
            s => s.SetProperty(d => d.UpdatedUtc, DateTime.UtcNow.AddHours(-25))));
        (await setup.Performer.GetAsync($"{setup.Link}/review")).StatusCode.Should().Be(HttpStatusCode.Found);
        await using (var scope = _app.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<DraftService>().CleanupAsync(default)).Should().Be(1);
        }

        await setup.Performer.SubmitAsync($"{setup.Link}/details", "performer", await FieldsAsync(setup));
        var participation = await DatabaseAsync(db => db.Participations.Select(p => p.Id).SingleAsync());
        await setup.Owner.SubmitAsync(setup.Performers, "participations", new() { ["Change.Revoke"] = participation.ToString() });

        (await DatabaseAsync(db => db.StagedDetails.CountAsync())).Should().Be(0);
    }
}
