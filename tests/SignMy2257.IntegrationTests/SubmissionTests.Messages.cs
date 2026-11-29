using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Infrastructure.Email;
using SignMy2257.Infrastructure.Persistence;

namespace SignMy2257.IntegrationTests;

/// <summary>The message log and opting out of optional messages.</summary>
public sealed partial class SubmissionTests
{
    private const string SuspensionKind = "company-suspended";

    private async Task DeliverAsync()
    {
        await using var scope = _app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OutboxProcessor>().ProcessDueAsync(CancellationToken.None);
    }

    /// <summary>Suspends a new company and returns the opt-out path in the email its owner received.</summary>
    private async Task<(Browser Admin, Guid Company, string OptOut)> SuspensionEmailAsync()
    {
        await SubmittedAsync();
        var company = await CompanyAsync();
        var admin = await AdminAsync();
        await SuspendAsync(admin, company);
        var message = await _app.LatestEmailAsync(Owner);
        var path = message.Body[(message.Body.IndexOf("/opt-out/", StringComparison.Ordinal))..].Trim();
        return (admin, company, path);
    }

    private static Task<HttpResponseMessage> ConfirmOptOutAsync(Browser browser, string path) =>
        browser.Client.PostAsync($"{path}/confirm", new FormUrlEncodedContent([]));

    private async Task SuspendAgainAsync(Browser admin, Guid company)
    {
        await ReinstateAsync(admin, company);
        await SuspendAsync(admin, company);
        await DeliverAsync();
    }

    private int SuspensionEmails() => _app.Email.Sent.Count(m => m.Subject.Contains("suspended"));

    private Task<List<OutboxMessage>> LoggedAsync(string kind) =>
        DatabaseAsync(db => db.Outbox.AsNoTracking().Where(m => m.Kind == kind).OrderBy(m => m.CreatedUtc).ToListAsync());

    [Fact]
    public async Task MessageLog_SentMessage_KeepsCompanyKindTimeAndStatusWithoutContent()
    {
        var (_, company, _) = await SuspensionEmailAsync();

        var row = (await LoggedAsync(SuspensionKind)).Single();

        row.OrgId.Should().Be(company);
        row.CreatedUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        row.SentUtc.Should().NotBeNull();
        row.WithheldUtc.Should().BeNull();
        row.PayloadProtected.Should().BeNull();
        (await LoggedAsync("account-confirm")).Should().OnlyContain(m => m.OrgId == null);
    }

    [Fact]
    public async Task OptOutLink_OpenedOnly_BlocksNothing()
    {
        var (admin, company, path) = await SuspensionEmailAsync();
        var visitor = _app.NewBrowser(accepted: false);

        var page = await visitor.GetAsync(path);
        await SuspendAgainAsync(admin, company);

        page.StatusCode.Should().Be(HttpStatusCode.OK);
        page.Headers.Contains("Set-Cookie").Should().BeFalse();
        (await page.Content.ReadAsStringAsync()).Should().Contain("Stop these messages").And.NotContain(Owner);
        (await DatabaseAsync(db => db.Suppressions.CountAsync())).Should().Be(0);
        SuspensionEmails().Should().Be(2);
    }

    [Fact]
    public async Task OptOut_ConfirmedWithoutAcceptingCookies_WithholdsOptionalMessagesAndStoresOnlyAHash()
    {
        var (admin, company, path) = await SuspensionEmailAsync();
        var visitor = _app.NewBrowser(accepted: false);

        var confirmed = await ConfirmOptOutAsync(visitor, path);
        var again = await ConfirmOptOutAsync(visitor, path);
        var done = await visitor.GetAsync(confirmed.Headers.Location!.OriginalString);
        await SuspendAgainAsync(admin, company);

        confirmed.Headers.Location!.OriginalString.Should().Be("/opt-out/done");
        confirmed.Headers.Contains("Set-Cookie").Should().BeFalse();
        again.Headers.Location!.OriginalString.Should().Be("/opt-out/done");
        (await done.Content.ReadAsStringAsync()).Should().Contain("no more optional messages");
        var blocked = await DatabaseAsync(db => db.Suppressions.AsNoTracking().ToListAsync());
        blocked.Should().ContainSingle().Which.AddressHash.Should().MatchRegex("^[0-9a-f]{64}$");
        SuspensionEmails().Should().Be(1);
        var withheld = (await LoggedAsync(SuspensionKind))[^1];
        withheld.WithheldUtc.Should().NotBeNull();
        withheld.SentUtc.Should().BeNull();
        withheld.PayloadProtected.Should().BeNull();
    }

    [Fact]
    public async Task OptOut_BlockedAddress_StillReceivesAccountAndMemberMessages()
    {
        var (_, _, path) = await SuspensionEmailAsync();
        await ConfirmOptOutAsync(_app.NewBrowser(), path);
        var visitor = _app.NewBrowser();

        await visitor.SubmitAsync("/account/forgot-password", "forgot", new() { ["Input.Email"] = Owner });
        var reset = await _app.LatestEmailAsync(Owner);

        reset.Subject.Should().Contain("Reset");
        reset.Body.Should().NotContain("/opt-out/");
    }

    [Theory]
    [InlineData("")]
    [InlineData("x")]
    public async Task OptOut_AlteredLink_IsRefused(string addition)
    {
        var (_, _, path) = await SuspensionEmailAsync();
        // Changing any character, or adding one, breaks the tag.
        var altered = addition.Length > 0 ? path + addition : path[..^10] + (path[^10] == 'A' ? 'B' : 'A') + path[^9..];
        var visitor = _app.NewBrowser();

        var confirmed = await ConfirmOptOutAsync(visitor, altered);
        var page = await visitor.GetAsync(confirmed.Headers.Location!.OriginalString);

        (await page.Content.ReadAsStringAsync()).Should().Contain("This link is not valid");
        (await DatabaseAsync(db => db.Suppressions.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task AdminRemovesBlock_AtThePersonsRequest_MessagesResumeAndAreAudited()
    {
        var (admin, company, path) = await SuspensionEmailAsync();
        await ConfirmOptOutAsync(_app.NewBrowser(), path);

        // Spelled differently, it is the same address.
        var removed = await PostAsync(admin, "/admin/opt-outs", "remove-opt-out",
            new() { ["Block.Email"] = $" {Owner.ToUpperInvariant()} " });
        var absent = await PostAsync(admin, "/admin/opt-outs", "remove-opt-out", new() { ["Block.Email"] = Owner });
        await SuspendAgainAsync(admin, company);

        removed.Should().Contain("Block removed.");
        absent.Should().Contain("That address is not blocked.");
        SuspensionEmails().Should().Be(2);
        (await DatabaseAsync(db => db.AuditEvents.CountAsync(a => a.Action == "suppression.removed"))).Should().Be(1);
    }

    [Fact]
    public async Task OptOutAdministration_ByAnOwner_IsRefused()
    {
        var setup = await SubmittedAsync();

        var response = await setup.Owner.GetAsync("/admin/opt-outs");

        response.StatusCode.Should().NotBe(HttpStatusCode.OK);
    }
}
