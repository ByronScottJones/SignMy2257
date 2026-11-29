using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Productions;

namespace SignMy2257.IntegrationTests;

/// <summary>Review marking, resubmission, and changes made after signing.</summary>
public sealed partial class SubmissionTests
{
    private Task<Submission> LatestAsync() =>
        DatabaseAsync(db => db.Submissions.AsNoTracking().OrderByDescending(s => s.Version).FirstAsync());

    private static async Task<string> HtmlAsync(Browser browser, string path) =>
        await (await browser.GetAsync(path)).Content.ReadAsStringAsync();

    private async Task<(Setup Setup, string Record, Submission Submission)> ReviewableAsync()
    {
        var setup = await SubmittedAsync();
        return (setup, await RecordPathAsync(setup), await LatestAsync());
    }

    private static async Task<string> RejectAsync(Setup setup, string record, Guid submissionId, string reason = "The ID is blurred")
    {
        var response = await setup.Owner.SubmitAsync(record, "resubmit",
            new() { ["Resubmit.SubmissionId"] = submissionId.ToString(), ["Resubmit.Reason"] = reason });
        return await response.Content.ReadAsStringAsync();
    }

    private static string LinkIn(string html) =>
        Regex.Match(html, "value=\"https://signmy.example.com(/invite/[^\"]+)\"").Groups[1].Value;

    private static Task<HttpResponseMessage> ReviewAsync(Setup setup, string record, Guid submissionId) =>
        setup.Owner.SubmitAsync(record, "review", new() { ["Review.SubmissionId"] = submissionId.ToString() });

    [Fact]
    public async Task Review_Marking_RecordsTheFirstMemberAndTime()
    {
        var (setup, record, submission) = await ReviewableAsync();
        (await HtmlAsync(setup.Owner, setup.Performers)).Should().Contain("Not yet reviewed");
        await DatabaseAsync(db => db.Productions.ExecuteUpdateAsync(
            s => s.SetProperty(p => p.LastUpdateUtc, DateTime.UtcNow.AddDays(-10))));

        var html = await (await ReviewAsync(setup, record, submission.Id)).Content.ReadAsStringAsync();

        html.Should().Contain("Reviewed by owner@example.com").And.NotContain("Not yet reviewed")
            .And.NotContain("Mark reviewed");
        var first = await LatestAsync();
        first.ReviewedUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        first.ReviewedByUserId.Should().NotBeNull();
        (await DatabaseAsync(db => db.Productions.Select(p => p.LastUpdateUtc).SingleAsync()))
            .Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        (await DatabaseAsync(db => db.Participations.Select(p => p.State).SingleAsync())).Should().Be(ParticipationState.Submitted);
        (await HtmlAsync(setup.Owner, setup.Performers)).Should().Contain(">Reviewed<").And.NotContain("Not yet reviewed");
        (await DatabaseAsync(db => db.AuditEvents.Select(e => e.Action).ToListAsync())).Should().Contain("submission.reviewed");
    }

    [Fact]
    public async Task Resubmission_Request_RejectsKeepsTheRecordAndShowsTheReason()
    {
        var (setup, record, submission) = await ReviewableAsync();

        var html = await RejectAsync(setup, record, submission.Id);

        var link = LinkIn(html);
        link.Should().NotBeEmpty().And.NotBe(setup.Link);
        html.Should().Contain("Rejected").And.Contain("The ID is blurred").And.NotContain("Mark reviewed");
        (await DatabaseAsync(db => db.Participations.Select(p => p.State).SingleAsync())).Should().Be(ParticipationState.Rejected);
        (await LatestAsync()).RejectionReasonProtected.Should().NotBeNull().And.NotContain("blurred");
        (await setup.Owner.GetAsync($"{record}/pdf")).StatusCode.Should().Be(HttpStatusCode.OK);
        foreach (var page in new[] { link, $"{link}/details" })
        {
            (await HtmlAsync(setup.Performer, page)).Should().Contain("asked you to submit again").And.Contain("The ID is blurred");
        }

        (await HtmlAsync(setup.Performer, setup.Link)).Should().Contain("This invitation link is not valid");
        (await HtmlAsync(setup.Owner, setup.Performers)).Should().Contain("Rejected").And.Contain("New link").And.Contain("View record");
        _app.Logs.Lines.Should().NotContain(line => line.Contains("blurred"));
    }

    [Fact]
    public async Task Resubmission_Submitted_IsANewVersionBesideTheRejectedOne()
    {
        var (setup, record, first) = await ReviewableAsync();
        var again = setup with { Link = LinkIn(await RejectAsync(setup, record, first.Id)) };
        foreach (var kind in new[] { "IdFront", "Face" })
        {
            await again.Performer.SubmitFilesAsync($"{again.Link}/photos/{kind}", "upload", [], ("photo", TestImages.Jpeg(1300, 900)));
        }

        (await SubmitAsync(again, await FieldsAsync(again))).StatusCode.Should().Be(HttpStatusCode.Found);

        (await LatestAsync()).Version.Should().Be(2);
        (await DatabaseAsync(db => db.Participations.Select(p => p.State).SingleAsync())).Should().Be(ParticipationState.Submitted);
        var latest = await HtmlAsync(setup.Owner, record);
        latest.Should().Contain("Not yet reviewed").And.Contain("Version 2, signed").And.Contain("?version=1")
            .And.Contain("Mark reviewed");
        var old = await HtmlAsync(setup.Owner, $"{record}?version=1");
        old.Should().Contain("Rejected").And.Contain("The ID is blurred").And.NotContain("Mark reviewed")
            .And.NotContain("name=\"Resubmit.Reason\"").And.Contain("documents/IdFront?version=1");
        var firstPdf = await (await setup.Owner.GetAsync($"{record}/pdf?version=1")).Content.ReadAsByteArrayAsync();
        var secondPdf = await (await setup.Owner.GetAsync($"{record}/pdf")).Content.ReadAsByteArrayAsync();
        firstPdf.Should().NotEqual(secondPdf);
        (await setup.Owner.GetAsync($"{record}/documents/Face?version=1")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await setup.Owner.GetAsync($"{record}/pdf?version=3")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await HtmlAsync(setup.Performer, again.Link)).Should().NotContain("The ID is blurred");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(501)]
    public async Task Resubmission_BadReason_ChangesNothing(int length)
    {
        var (setup, record, submission) = await ReviewableAsync();

        var html = await RejectAsync(setup, record, submission.Id, new string('x', length));

        html.Should().Contain("id=\"error-Reason\"");
        LinkIn(html).Should().BeEmpty();
        (await LatestAsync()).RejectedUtc.Should().BeNull();
    }

    [Fact]
    public async Task Review_OfAnotherRecordThanTheCurrentOne_IsRefused()
    {
        var (setup, record, _) = await ReviewableAsync();

        var html = await (await ReviewAsync(setup, record, Guid.NewGuid())).Content.ReadAsStringAsync();

        html.Should().Contain("This record has changed");
        (await LatestAsync()).ReviewedUtc.Should().BeNull();
    }

    [Fact]
    public async Task Review_NotAMemberOrArchived_IsRefused()
    {
        var (setup, record, submission) = await ReviewableAsync();
        var participation = submission.ParticipationId;
        var production = Guid.Parse(setup.Production);
        var owner = await DatabaseAsync(db => db.Users.Select(u => u.Id).SingleAsync());

        async Task<(Outcome Review, Outcome Reject)> ActAsync(Guid user)
        {
            await using var scope = _app.Services.CreateAsyncScope();
            var reviews = scope.ServiceProvider.GetRequiredService<ReviewService>();
            var reviewed = await reviews.MarkReviewedAsync(user, production, participation, submission.Id, default);
            var rejected = await reviews.RequestResubmissionAsync(user, production, participation, submission.Id, "No", null, default);
            return (reviewed.Outcome, rejected.Result.Outcome);
        }

        (await ActAsync(Guid.NewGuid())).Should().Be((Outcome.NotFound, Outcome.NotFound));
        await setup.Owner.SubmitAsync($"/productions/{setup.Production}", "archive", []);
        (await ActAsync(owner)).Should().Be((Outcome.Invalid, Outcome.Invalid));
        (await HtmlAsync(setup.Owner, record)).Should().NotContain("Mark reviewed").And.NotContain("name=\"Resubmit.Reason\"");
        (await LatestAsync()).Should().Match<Submission>(s => s.ReviewedUtc == null && s.RejectedUtc == null);
    }

    [Fact]
    public async Task Resubmission_Revoked_EndsTheLinkAndKeepsTheRecord()
    {
        var (setup, record, submission) = await ReviewableAsync();
        var link = LinkIn(await RejectAsync(setup, record, submission.Id));

        await setup.Owner.SubmitAsync(setup.Performers, "participations",
            new() { ["Change.Revoke"] = submission.ParticipationId.ToString() });

        (await DatabaseAsync(db => db.Participations.Select(p => p.State).SingleAsync())).Should().Be(ParticipationState.Revoked);
        (await HtmlAsync(setup.Performer, link)).Should().Contain("This invitation link is not valid");
        (await setup.Owner.GetAsync($"{record}/pdf")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await HtmlAsync(setup.Owner, setup.Performers)).Should().Contain("View record");
    }

    [Theory]
    [InlineData("2020-01-01", false)]
    [InlineData("2000-01-01", true)]
    public async Task Changes_ToTheProduction_AreFlagged(string date, bool underAge)
    {
        var (setup, record, _) = await ReviewableAsync();
        (await HtmlAsync(setup.Owner, setup.Performers)).Should().NotContain("Details changed").And.NotContain("Check age or ID");
        (await HtmlAsync(setup.Owner, record)).Should().NotContain("details changed");

        await setup.Owner.SubmitAsync($"/productions/{setup.Production}", "production", new()
        {
            ["Input.Title"] = "Renamed Title",
            ["Input.OriginalDate"] = date,
            ["Input.Location"] = "Springfield Studio",
        });

        var list = await HtmlAsync(setup.Owner, setup.Performers);
        list.Should().Contain("Details changed since signing");
        list.Contains("Check age or ID").Should().Be(underAge);
        var html = await HtmlAsync(setup.Owner, record);
        html.Should().Contain("The production details changed.").And.NotContain("producer or custodian details changed");
        html.Contains("was under 18").Should().Be(underAge);
    }

    [Fact]
    public async Task Changes_ToTheProducer_AreFlagged()
    {
        var (setup, record, _) = await ReviewableAsync();
        var company = await DatabaseAsync(db => db.ProducerOrgs.Select(o => o.Id).SingleAsync());

        var fields = Browser.CompanyFields();
        fields["Input.CustodianName"] = "New Custodian";
        await setup.Owner.SubmitAsync($"/companies/{company}", "company", fields);

        (await HtmlAsync(setup.Owner, record)).Should().Contain("The producer or custodian details changed.")
            .And.NotContain("The production details changed.");
    }
}
