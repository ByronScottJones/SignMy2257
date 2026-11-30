using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Email;
using Xunit;

namespace SignMy2257.IntegrationTests;

public sealed partial class SubmissionTests
{
    private const string Digest = "daily SignMy2257 messages";

    private static Task<string> SetDeliveryAsync(Browser browser, string mode, string at = "09:00", string zone = "UTC") =>
        PostAsync(browser, "/profile/email", "email-delivery",
            new() { ["Delivery.Mode"] = mode, ["Delivery.Time"] = at, ["Delivery.TimeZone"] = zone });

    private async Task<Browser> CombinedRecipientAsync(string email = PerformerAddress)
    {
        var recipient = _app.NewBrowser();
        await recipient.SignUpAsync(_app, email);
        await SetDeliveryAsync(recipient, "combined");
        return recipient;
    }

    /// <summary>Starts the test's clock before 09:00 UTC, so that the day's email is still to come.</summary>
    private DateTime Morning()
    {
        var morning = DateTime.UtcNow.Date.AddDays(1).AddHours(6);
        _app.Clock.Now = morning;
        return morning;
    }

    private async Task DeliverAtAsync(DateTime utc)
    {
        _app.Clock.Now = utc;
        await DeliverAsync();
    }

    /// <summary>A second company with its own production, and its performers page.</summary>
    private async Task<Setup> OtherCompanyAsync(Setup setup)
    {
        var owner = _app.NewBrowser();
        await owner.SignUpAsync(_app, Partner);
        var company = await owner.CreateCompanyAsync(PartnerCompany);
        var created = await owner.SubmitAsync($"/companies/{company}/productions/new", "production", new()
        {
            ["Input.Title"] = "Partner Title",
            ["Input.OriginalDate"] = DateTime.UtcNow.ToString("yyyy-MM-dd"),
            ["Input.Location"] = "Elsewhere",
        });
        var production = created.Headers.Location!.OriginalString.Split('?')[0].Split('/')[^1];
        return setup with { Owner = owner, Production = production, Performers = $"/productions/{production}/performers" };
    }

    [Fact]
    public async Task Digest_ItemsFromTwoCompanies_ArriveAsOneEmailAtTheChosenTime()
    {
        var setup = await SubmittedAsync();
        var other = await OtherCompanyAsync(setup);
        await DeliverAsync();
        await CombinedRecipientAsync();
        var morning = Morning();
        var first = ShownLink(await InviteAsync(setup, "Secret Reference"));
        var second = ShownLink(await InviteAsync(other, "Other Reference"));
        var before = SentTo(PerformerAddress).Count;

        await DeliverAsync();
        await DeliverAtAsync(morning.Date.AddHours(9).AddSeconds(-1));
        var early = SentTo(PerformerAddress).Count;
        await DeliverAtAsync(morning.Date.AddHours(9));
        await DeliverAsync();

        early.Should().Be(before);
        var email = SentTo(PerformerAddress).Should().ContainSingle(m => m.Subject.Contains(Digest)).Which;
        SentTo(PerformerAddress).Should().HaveCount(before + 1);
        email.Body.Should().Contain("Example Studios:\n").And.Contain($"{PartnerCompany}:\n").And.Contain(first)
            .And.Contain(second).And.Contain("expires on");
        Regex.Matches(email.Body, "/opt-out/").Should().HaveCount(1);
        (email.Subject + email.Body).Should().NotContain("Signed Title").And.NotContain("Partner Title")
            .And.NotContain("Reference");
        var logged = await LoggedAsync(MessagePolicy.Invitation);
        logged.Should().HaveCount(2).And.OnlyContain(m => m.SentUtc != null && m.PayloadProtected == null);
    }

    [Fact]
    public async Task Digest_Items_CountOnceAgainstTheLimits()
    {
        var setup = await SubmittedAsync();
        var recipient = await CombinedRecipientAsync();
        await SetDailyLimitAsync(recipient, "2");
        var morning = Morning();
        await InviteAsync(setup, "First");
        await InviteAsync(setup, "Second");
        await DeliverAsync();

        var refused = await InviteAsync(setup, "Third");
        await DeliverAtAsync(morning.Date.AddHours(9));

        refused.Should().Contain("reached its limit");
        (await HtmlAsync(setup.Owner, $"/companies/{await CompanyAsync()}")).Should().Contain("2 of 20 this month");
    }

    [Fact]
    public async Task Digest_ItemNoLongerLive_IsLeftOut()
    {
        var setup = await SubmittedAsync();
        await CombinedRecipientAsync();
        var morning = Morning();
        var revoked = ShownLink(await InviteAsync(setup, "First"));
        await ChangeAsync(setup, "Revoke");
        var kept = ShownLink(await InviteAsync(setup, "Second"));
        await DeliverAsync();

        await DeliverAtAsync(morning.Date.AddHours(9));

        SentTo(PerformerAddress).Single(m => m.Subject.Contains(Digest)).Body.Should().Contain(kept)
            .And.NotContain(revoked);
        (await LoggedAsync(MessagePolicy.Invitation)).Count(m => m.WithheldUtc != null).Should().Be(1);
    }

    [Fact]
    public async Task Digest_AddressOptedOutWhileWaiting_SendsNothing()
    {
        var setup = await SubmittedAsync();
        await CombinedRecipientAsync();
        var morning = Morning();
        await InviteAsync(setup, "First");
        await DeliverAsync();
        await using (var scope = _app.Services.CreateAsyncScope())
        {
            var suppressions = scope.ServiceProvider.GetRequiredService<SuppressionService>();
            (await suppressions.BlockAsync(suppressions.Token(PerformerAddress), CancellationToken.None))
                .Should().BeTrue();
        }

        await DeliverAtAsync(morning.Date.AddHours(9));

        SentTo(PerformerAddress).Should().NotContain(m => m.Subject.Contains(Digest));
        (await LoggedAsync(MessagePolicy.Invitation)).Single().WithheldUtc.Should().NotBeNull();
    }

    [Fact]
    public async Task Digest_CompletionNotices_SayOnlyHowManyFormsWereSubmitted()
    {
        var setup = await SecondPerformerAsync(PerformerAddress);
        await DeliverAsync();
        await SetDeliveryAsync(setup.Owner, "combined");
        var morning = Morning();
        await SignAsync(setup);
        await DeliverAsync();
        var before = SentTo(Owner).Count;

        await DeliverAtAsync(morning.Date.AddHours(9));

        var email = SentTo(Owner).Should().HaveCount(before + 1).And.Subject.Last();
        email.Body.Should().StartWith("A performer form was submitted.\n\n").And.Contain("/opt-out/");
        (email.Subject + email.Body).Should().NotContain("Signed Title").And.NotContain("Łukasz")
            .And.NotContain("Second");
    }

    [Fact]
    public async Task Digest_SwitchingBackToSeparate_SendsWhatWaitsNow()
    {
        var setup = await SubmittedAsync();
        var recipient = await CombinedRecipientAsync();
        Morning();
        var link = ShownLink(await InviteAsync(setup, "First"));
        await DeliverAsync();

        await SetDeliveryAsync(recipient, "separate");
        await DeliverAsync();

        SentTo(PerformerAddress).Should().ContainSingle(m => m.Body.Contains(link))
            .Which.Subject.Should().Contain("invites you");
    }

    [Fact]
    public async Task Digest_ChangedTime_MovesWhatWaits()
    {
        var setup = await SubmittedAsync();
        var recipient = await CombinedRecipientAsync();
        var morning = Morning();
        await InviteAsync(setup, "First");
        await DeliverAsync();

        await SetDeliveryAsync(recipient, "combined", "07:00");
        await DeliverAsync();
        await DeliverAtAsync(morning.Date.AddHours(7));

        SentTo(PerformerAddress).Should().ContainSingle(m => m.Subject.Contains(Digest));
    }

    [Fact]
    public async Task Digest_FailedSend_IsRetriedAsOneEmail()
    {
        var setup = await SubmittedAsync();
        await CombinedRecipientAsync();
        var morning = Morning();
        await InviteAsync(setup, "First");
        await InviteAsync(setup, "Second");
        await DeliverAsync();
        _app.Email.FailTo = PerformerAddress;
        await DeliverAtAsync(morning.Date.AddHours(9));
        _app.Email.FailTo = null;

        await DeliverAtAsync(morning.Date.AddHours(9).AddMinutes(1));

        SentTo(PerformerAddress).Should().ContainSingle(m => m.Subject.Contains(Digest));
        (await LoggedAsync(MessagePolicy.Invitation)).Should()
            .OnlyContain(m => m.Attempts == 1 && m.SentUtc != null);
    }

    [Fact]
    public async Task Digest_AccountDeletedWhileWaiting_SendsSeparately()
    {
        var setup = await SubmittedAsync();
        var recipient = await CombinedRecipientAsync();
        var morning = Morning();
        var link = ShownLink(await InviteAsync(setup, "First"));
        await DeliverAsync();
        await recipient.SubmitAsync(
            "/profile/security", "delete-account", new() { ["Delete.DeletePassword"] = Browser.Password });

        await DeliverAtAsync(morning.Date.AddHours(9));
        await DeliverAsync();

        SentTo(PerformerAddress).Should().ContainSingle(m => m.Body.Contains(link))
            .Which.Subject.Should().Contain("invites you");
    }

    [Fact]
    public async Task Digest_AccountMessages_AreSentAtOnce()
    {
        await CombinedRecipientAsync();
        Morning();

        await _app.NewBrowser().SubmitAsync(
            "/account/forgot-password", "forgot", new() { ["Input.Email"] = PerformerAddress });
        await DeliverAsync();

        SentTo(PerformerAddress).Should().Contain(m => m.Subject.Contains("Reset"));
    }

    [Theory]
    [InlineData("combined", "25:00", "UTC", "Enter a time as hours and minutes")]
    [InlineData("combined", "", "UTC", "Enter a time as hours and minutes")]
    [InlineData("combined", "09:00", "Nowhere/City", "Choose a time zone.")]
    [InlineData("weekly", "09:00", "UTC", "Choose how performer emails arrive.")]
    public async Task DeliveryChoice_Invalid_IsRefused(string mode, string at, string zone, string message)
    {
        var browser = _app.NewBrowser();
        await browser.SignUpAsync(_app, PerformerAddress);

        var html = await SetDeliveryAsync(browser, mode, at, zone);

        html.Should().Contain(message);
        (await DatabaseAsync(db => db.Users.Select(u => u.DigestMinutes).SingleAsync())).Should().BeNull();
    }

    [Fact]
    public async Task DeliveryChoice_Saved_IsShownAgain()
    {
        var recipient = await CombinedRecipientAsync();

        await SetDeliveryAsync(recipient, "combined", "18:45", "America/New_York");
        var html = await HtmlAsync(recipient, "/profile/email");

        html.Should().Contain("value=\"18:45\"").And.MatchRegex("value=\"America/New_York\" selected")
            .And.MatchRegex("value=\"combined\" selected");
    }
}
