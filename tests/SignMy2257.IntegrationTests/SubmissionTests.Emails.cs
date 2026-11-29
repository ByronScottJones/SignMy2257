using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Email;
using SignMy2257.Infrastructure.Persistence;

namespace SignMy2257.IntegrationTests;

/// <summary>Emailed invitations, reminders, completion notices, and the monthly email limit.</summary>
public sealed partial class SubmissionTests
{
    private const string PerformerAddress = "performer.two@example.com";
    private const string Copy = "You can still copy the invitation link.";

    private static Task<string> InviteAsync(Setup setup, string label, string email = PerformerAddress) =>
        PostAsync(setup.Owner, setup.Performers, "invite-performer",
            new() { ["Invite.Label"] = label, ["Invite.Email"] = email });

    private static string ShownLink(string html) =>
        Regex.Match(html, "value=\"https://signmy.example.com(/invite/[^\"]+)\"").Groups[1].Value;

    private List<EmailMessage> SentTo(string address) => _app.Email.Sent.Where(m => m.To == address).ToList();

    private Task<Participation> InvitedAsync() =>
        DatabaseAsync(db => db.Participations.AsNoTracking().SingleAsync(p => p.State != ParticipationState.Submitted));

    private Task<Dictionary<string, string>> ParticipationFieldsAsync(string action, Participation participation) =>
        Task.FromResult(new Dictionary<string, string> { [$"Change.{action}"] = participation.Id.ToString() });

    private async Task<string> ChangeAsync(Setup setup, string action) => await PostAsync(
        setup.Owner, setup.Performers, "participations", await ParticipationFieldsAsync(action, await InvitedAsync()));

    private Task AgeMessagesAsync(DateTime created) => DatabaseAsync(db =>
        db.Outbox.ExecuteUpdateAsync(s => s.SetProperty(m => m.CreatedUtc, created)));

    [Fact]
    public async Task Invitation_WithAddress_EmailsOnlyCompanyLinkExpiryAndOptOut()
    {
        var setup = await SubmittedAsync();

        var html = await InviteAsync(setup, "Secret Reference");
        await DeliverAsync();

        html.Should().Contain("The link was queued for email.");
        var message = SentTo(PerformerAddress).Should().ContainSingle().Which;
        message.Subject.Should().Be("Example Studios invites you to complete a form");
        message.Body.Should().Contain(ShownLink(html)).And.Contain("expires on").And.Contain("/opt-out/");
        (message.Subject + message.Body).Should().NotContain("Signed Title").And.NotContain("Secret Reference");
        (await InvitedAsync()).EmailProtected.Should().NotBeNull().And.NotContain("example.com");
        (await HtmlAsync(setup.Owner, setup.Performers)).Should().Contain("Emailed").And.Contain("Send reminder");
        (await _app.NewBrowser().GetAsync(ShownLink(html))).IsSuccessStatusCode.Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Invitation_WithoutAddress_SendsAndKeepsNothing(string email)
    {
        var setup = await SubmittedAsync();

        var html = await InviteAsync(setup, "Second", email);

        ShownLink(html).Should().NotBeEmpty();
        (await LoggedAsync(MessagePolicy.Invitation)).Should().BeEmpty();
        (await InvitedAsync()).EmailProtected.Should().BeNull();
        html.Should().NotContain("Send reminder");
    }

    [Fact]
    public async Task Invitation_InvalidAddress_CreatesNothing()
    {
        var setup = await SubmittedAsync();

        var html = await InviteAsync(setup, "Second", "not an address");

        html.Should().Contain("Enter a valid email address, or leave it empty.");
        (await DatabaseAsync(db => db.Participations.CountAsync())).Should().Be(1);
    }

    [Fact]
    public async Task Reminder_ReplacesTheLink()
    {
        var setup = await SubmittedAsync();
        var first = ShownLink(await InviteAsync(setup, "Second"));
        await DeliverAsync();

        var second = ShownLink(await ChangeAsync(setup, "Remind"));
        await DeliverAsync();

        second.Should().NotBeEmpty().And.NotBe(first);
        SentTo(PerformerAddress)[^1].Subject.Should().StartWith("Reminder: Example Studios");
        SentTo(PerformerAddress)[^1].Body.Should().Contain(second);
        (await HtmlAsync(_app.NewBrowser(), first)).Should().Contain("This invitation link is not valid.");
        (await HtmlAsync(_app.NewBrowser(), second)).Should().NotContain("This invitation link is not valid.");
    }

    [Fact]
    public async Task MonthlyLimit_Reached_StillGivesTheLinkAndStartsAgainNextMonth()
    {
        var setup = await SubmittedAsync();
        await DeliverAsync();
        // Last month's completion notice does not count.
        await AgeMessagesAsync(MessagePolicy.MonthStartUtc(DateTime.UtcNow).AddSeconds(-1));
        var company = await CompanyAsync();
        await OverrideAsync(company, (LimitKind.EmailsPerMonth, 1));

        var allowed = await InviteAsync(setup, "Second");
        var refused = await InviteAsync(setup, "Third", "performer.three@example.com");
        var plan = await HtmlAsync(setup.Owner, $"/companies/{company}");
        await DeliverAsync();

        allowed.Should().Contain("queued for email");
        refused.Should().Contain($"Monthly email limit reached (1 of 1). {Copy}");
        ShownLink(refused).Should().NotBeEmpty();
        plan.Should().Contain("1 of 1 this month");
        SentTo("performer.three@example.com").Should().BeEmpty();
        (await DatabaseAsync(db => db.Participations.CountAsync())).Should().Be(3);

        await AgeMessagesAsync(MessagePolicy.MonthStartUtc(DateTime.UtcNow).AddSeconds(-1));
        (await InviteAsync(setup, "Fourth", "performer.four@example.com")).Should().Contain("queued for email");
    }

    [Fact]
    public async Task RecipientLimit_FourthInOneDay_IsRefusedUntilTheDayHasPassed()
    {
        var setup = await SubmittedAsync();
        await InviteAsync(setup, "Second");
        await DeliverAsync();
        await ChangeAsync(setup, "Remind");
        await DeliverAsync();
        await ChangeAsync(setup, "Remind");
        await DeliverAsync();

        var fourth = await ChangeAsync(setup, "Remind");

        fourth.Should().Contain($"3 invitations or reminders in 24 hours, so nothing was emailed. {Copy}");
        ShownLink(fourth).Should().NotBeEmpty();
        SentTo(PerformerAddress).Should().HaveCount(3);

        await AgeMessagesAsync(DateTime.UtcNow.AddHours(-25));
        await DeliverAsync();
        (await DatabaseAsync(db => db.Outbox.CountAsync(m => m.RecipientHash != null))).Should().Be(0);
        (await ChangeAsync(setup, "Remind")).Should().Contain("queued for email");
    }

    [Fact]
    public async Task Invitation_OptedOutAddress_SaysWhyAndSendsNothing()
    {
        var setup = await SubmittedAsync();
        await InviteAsync(setup, "Second");
        await DeliverAsync();
        var body = SentTo(PerformerAddress).Single().Body;
        await ConfirmOptOutAsync(_app.NewBrowser(), body[body.IndexOf("/opt-out/", StringComparison.Ordinal)..].Trim());

        var html = await ChangeAsync(setup, "Remind");
        await DeliverAsync();

        html.Should().Contain($"That address has opted out of messages, so nothing was emailed. {Copy}");
        ShownLink(html).Should().NotBeEmpty();
        SentTo(PerformerAddress).Should().ContainSingle();
        (await LoggedAsync(MessagePolicy.Reminder)).Should().BeEmpty();
    }

    [Theory]
    [InlineData("Revoke")]
    [InlineData("Reissue")]
    public async Task WaitingEmail_LinkReplacedOrRevoked_IsNotSent(string action)
    {
        var setup = await SubmittedAsync();
        await InviteAsync(setup, "Second");

        await PostAsync(setup.Owner, setup.Performers, "participations",
            await ParticipationFieldsAsync(action, await InvitedAsync()));
        await DeliverAsync();

        SentTo(PerformerAddress).Should().BeEmpty();
        (await LoggedAsync(MessagePolicy.Invitation)).Single().WithheldUtc.Should().NotBeNull();
        var stored = await DatabaseAsync(db => db.Participations.AsNoTracking()
            .Where(p => p.State != ParticipationState.Submitted).Select(p => p.EmailProtected).SingleAsync());
        (stored is null).Should().Be(action == "Revoke");
    }

    [Fact]
    public async Task WaitingEmail_CompanySuspended_IsNotSent()
    {
        var setup = await SubmittedAsync();
        // Signing the administrator in delivers waiting mail, so it comes first.
        var admin = await AdminAsync();
        await InviteAsync(setup, "Second");

        await SuspendAsync(admin, await CompanyAsync());
        await DeliverAsync();

        SentTo(PerformerAddress).Should().BeEmpty();
    }

    [Fact]
    public async Task FailedEmail_AfterEveryRetry_IsShownToTheProducerAndCountsOnce()
    {
        var setup = await SubmittedAsync();
        await DeliverAsync();
        await InviteAsync(setup, "Second");
        _app.Email.FailTo = PerformerAddress;

        for (var attempt = 0; attempt <= OutboxProcessor.MaxRetries; attempt++)
        {
            await DatabaseAsync(db =>
                db.Outbox.ExecuteUpdateAsync(s => s.SetProperty(m => m.NextAttemptUtc, DateTime.UnixEpoch)));
            await DeliverAsync();
        }

        (await HtmlAsync(setup.Owner, setup.Performers)).Should().Contain("Email failed");
        // The completion notice of the first performer, and this invitation.
        (await HtmlAsync(setup.Owner, $"/companies/{await CompanyAsync()}")).Should().Contain("2 of 20 this month");
    }

    [Fact]
    public async Task Submission_TellsTheIssuerOnlyThatAFormWasSubmitted()
    {
        await SubmittedAsync();

        await DeliverAsync();

        var notice = SentTo(Owner).Should().ContainSingle(m => m.Subject.Contains("submitted")).Which;
        notice.Body.Should().StartWith("A performer form was submitted.").And.Contain("/opt-out/");
        (notice.Subject + notice.Body).Should().NotContain("Signed Title").And.NotContain("Performer One")
            .And.NotContain("Łukasz");
    }

    [Fact]
    public async Task Submission_MonthlyLimitReached_SkipsTheNoticeAndErasesTheAddress()
    {
        var setup = await PrepareAsync();
        await OverrideAsync(await CompanyAsync(), (LimitKind.EmailsPerMonth, 0));
        await DatabaseAsync(db => db.Participations.ExecuteUpdateAsync(s => s.SetProperty(p => p.EmailProtected, "held")));

        (await SubmitAsync(setup, await FieldsAsync(setup))).StatusCode.Should().Be(System.Net.HttpStatusCode.Found);

        (await LoggedAsync(MessagePolicy.Completion)).Should().BeEmpty();
        (await DatabaseAsync(db => db.Participations.Select(p => p.EmailProtected).SingleAsync())).Should().BeNull();
    }

    [Fact]
    public async Task Resubmission_WithAddress_EmailsTheNewLink()
    {
        var (setup, record, submission) = await ReviewableAsync();

        var html = await PostAsync(setup.Owner, record, "resubmit", new()
        {
            ["Resubmit.SubmissionId"] = submission.Id.ToString(),
            ["Resubmit.Reason"] = "Retake the photo",
            ["Resubmit.Email"] = PerformerAddress,
        });
        await DeliverAsync();

        html.Should().Contain("queued for email");
        var message = SentTo(PerformerAddress).Should().ContainSingle().Which;
        message.Body.Should().Contain(ShownLink(html)).And.NotContain("Retake the photo");
        (await InvitedAsync()).EmailProtected.Should().NotBeNull();
    }
}
