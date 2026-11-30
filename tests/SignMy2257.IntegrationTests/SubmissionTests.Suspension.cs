using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Persistence;

namespace SignMy2257.IntegrationTests;

/// <summary>The administrator's company list, and suspension.</summary>
public sealed partial class SubmissionTests
{
    private const string Reason = "Unpaid abuse report 7";

    private async Task<Browser> AdminAsync()
    {
        var admin = _app.NewBrowser();
        await admin.SignUpAsync(_app, TestApp.AdminEmail);
        var security = await HtmlAsync(admin, "/profile/security");
        var key = Regex.Match(security, "id=\"authenticator-key\">([A-Z2-7]+)<").Groups[1].Value;
        await admin.SubmitAsync("/profile/security", "enable-2fa", new() { ["Enable.Code"] = AccountTests.Totp(key) });
        admin = _app.NewBrowser();
        await admin.LoginAsync(TestApp.AdminEmail);
        await admin.SubmitAsync("/account/login-2fa", "second-factor", new() { ["Input.Code"] = AccountTests.Totp(key) });
        return admin;
    }

    private Task<Guid> CompanyAsync() => DatabaseAsync(db => db.ProducerOrgs.Select(o => o.Id).SingleAsync());

    private static async Task<string> SearchAsync(Browser admin, string search, int? page = null)
    {
        var fields = new Dictionary<string, string> { ["Find.Search"] = search };
        if (page is { } number)
        {
            fields["Find.Page"] = number.ToString();
        }

        var response = await admin.SubmitAsync("/admin/companies", "company-search", fields);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static Task<HttpResponseMessage> SuspendAsync(Browser admin, Guid company, string reason = Reason) =>
        admin.SubmitAsync($"/admin/companies/{company}", "suspend-company", new() { ["Suspension.Reason"] = reason });

    private static Task<HttpResponseMessage> ReinstateAsync(Browser admin, Guid company) =>
        admin.SubmitAsync($"/admin/companies/{company}", "reinstate-company", []);

    private static async Task<string> PostAsync(
        Browser browser, string path, string form, Dictionary<string, string>? fields = null)
    {
        var response = await browser.SubmitAsync(path, form, fields ?? []);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private const string Refused = "The company is suspended";

    [Theory]
    [InlineData("studios", true)]
    [InlineData("OWNER@EXAMPLE", true)]
    [InlineData("", true)]
    [InlineData("nothing like it", false)]
    public async Task AdminSearch_ByNameOrOwnerAddress_ListsMatchesWithoutPerformerData(string search, bool found)
    {
        await SubmittedAsync();
        var admin = await AdminAsync();

        var html = await SearchAsync(admin, search);

        if (found)
        {
            html.Should().Contain("Example Studios").And.Contain(Owner).And.Contain("1 company");
        }
        else
        {
            html.Should().Contain("No companies match.").And.NotContain("Example Studios");
        }

        html.Should().NotContain("Performer One").And.NotContain("Łukasz");
    }

    [Fact]
    public async Task AdminSearch_TooLong_IsRefused()
    {
        var admin = await AdminAsync();

        (await SearchAsync(admin, new string('a', 255))).Should().Contain("Search must be 0 to 254 characters.");
    }

    [Fact]
    public async Task AdminSearch_ManyCompanies_ShowsTwentyFivePerPage()
    {
        await DatabaseAsync(db =>
        {
            for (var i = 1; i <= 30; i++)
            {
                db.ProducerOrgs.Add(new ProducerOrg
                {
                    Id = Guid.NewGuid(),
                    LegalName = $"Paged Company {i:00}",
                    ContactLegalName = "Contact",
                    CustodianName = "Custodian",
                    CustodianTitle = "Title",
                    AddressProtected = "unread",
                    CustodianAddressProtected = "unread",
                });
            }

            return db.SaveChangesAsync();
        });
        var admin = await AdminAsync();

        var first = await SearchAsync(admin, "paged");
        var second = await SearchAsync(admin, "paged", 2);

        first.Should().Contain("Paged Company 25").And.NotContain("Paged Company 26").And.Contain("Page 1 of 2");
        second.Should().Contain("Paged Company 26").And.Contain("Paged Company 30").And.NotContain("Paged Company 25");
    }

    [Fact]
    public async Task AdminCompanyPages_ForAnOwner_AreRefused()
    {
        var setup = await SubmittedAsync();
        var company = await CompanyAsync();

        foreach (var path in new[] { "/admin/companies", $"/admin/companies/{company}" })
        {
            (await setup.Owner.GetAsync(path)).Location().OriginalString.Should().Contain("/account/denied");
        }
    }

    [Fact]
    public async Task Suspend_WithoutAReason_IsRefused()
    {
        await SubmittedAsync();
        var admin = await AdminAsync();
        var company = await CompanyAsync();

        var html = await (await SuspendAsync(admin, company, " ")).Content.ReadAsStringAsync();

        html.Should().Contain("Reason is required.");
        (await DatabaseAsync(db => db.ProducerOrgs.Select(o => o.SuspendedUtc).SingleAsync())).Should().BeNull();
    }

    [Fact]
    public async Task Suspend_Twice_TellsOwnersOnceAndShowsTheReasonToOwnersOnly()
    {
        var setup = await SubmittedAsync();
        var admin = await AdminAsync();
        var company = await CompanyAsync();
        var member = _app.NewBrowser();
        await member.SignUpAsync(_app, "member@example.com");
        await setup.Owner.SubmitAsync($"/companies/{company}/members", "invite",
            new() { ["Invite.Email"] = "member@example.com", ["Invite.Role"] = "Member" });
        var join = TestApp.LinkIn(await _app.LatestEmailAsync("member@example.com"));
        await member.SubmitAsync(join, "join", []);

        (await SuspendAsync(admin, company)).StatusCode.Should().Be(HttpStatusCode.Found);
        // The suspend form is gone once suspended, so the second request goes to the service.
        await ServiceAsync<AdminCompanyService, Infrastructure.Companies.Result>(
            a => a.SuspendAsync(Guid.NewGuid(), company, "Second reason", CancellationToken.None));
        await DeliverAsync(DateTimeOffset.UtcNow);
        _app.Clock.Now = null;

        _app.Email.Sent.Where(m => m.Subject.Contains("suspended")).Should().ContainSingle()
            .Which.Should().Match<Infrastructure.Email.EmailMessage>(m => m.To == Owner && m.Body.Contains(Reason));
        (await HtmlAsync(setup.Owner, $"/companies/{company}")).Should().Contain("This company is suspended").And.Contain(Reason);
        (await HtmlAsync(member, $"/companies/{company}")).Should().Contain("This company is suspended").And.NotContain(Reason);
        (await DatabaseAsync(db => db.ProducerOrgs.Select(o => o.SuspensionReasonProtected).SingleAsync()))
            .Should().NotContain("abuse");
    }

    [Fact]
    public async Task Suspend_Company_RefusesCreatingInvitingAndSending()
    {
        var setup = await SubmittedAsync();
        var pending = await SecondPerformerAsync(setup);
        var record = await RecordPathAsync(setup);
        var submission = await LatestAsync();
        var admin = await AdminAsync();
        var company = await CompanyAsync();
        var second = await DatabaseAsync(db => db.Participations
            .Where(p => p.State == ParticipationState.Invited).Select(p => p.Id).SingleAsync());
        var joiner = _app.NewBrowser();
        await joiner.SignUpAsync(_app, "joiner@example.com");
        await setup.Owner.SubmitAsync($"/companies/{company}/members", "invite",
            new() { ["Invite.Email"] = "joiner@example.com", ["Invite.Role"] = "Member" });
        var join = TestApp.LinkIn(await _app.LatestEmailAsync("joiner@example.com"));
        await SuspendAsync(admin, company);
        var before = await DatabaseAsync(async db => new[]
        {
            await db.Productions.CountAsync(), await db.Participations.CountAsync(), await db.Invitations.CountAsync(),
            await db.OrgInvitations.CountAsync(), await db.OrgMembers.CountAsync(),
        });

        var refusals = new[]
        {
            await PostAsync(setup.Owner, $"/companies/{company}/productions/new", "production", new()
            {
                ["Input.Title"] = "Another", ["Input.OriginalDate"] = "2026-01-01", ["Input.Location"] = "Here",
            }),
            await PostAsync(setup.Owner, setup.Performers, "invite-performer", new() { ["Invite.Label"] = "Three" }),
            await PostAsync(setup.Owner, setup.Performers, "participations", new() { ["Change.Reissue"] = second.ToString() }),
            await RejectAsync(setup, record, submission.Id),
            await PostAsync(setup.Owner, $"/companies/{company}/members", "invite",
                new() { ["Invite.Email"] = "new@example.com", ["Invite.Role"] = "Member" }),
        };
        var joining = await joiner.GetAsync(join);
        if (joining.StatusCode == HttpStatusCode.OK)
        {
            await joiner.SubmitAsync(join, "join", []);
        }

        var link = await HtmlAsync(_app.NewBrowser(), pending);

        // Decoding text returns text.
        refusals.Select(WebUtility.HtmlDecode).Should().OnlyContain(html => html!.Contains(Refused));
        link.Should().Contain("This invitation link is not valid");
        (await DatabaseAsync(async db => new[]
        {
            await db.Productions.CountAsync(), await db.Participations.CountAsync(), await db.Invitations.CountAsync(),
            await db.OrgInvitations.CountAsync(), await db.OrgMembers.CountAsync(),
        })).Should().Equal(before);
        (await LatestAsync()).RejectedUtc.Should().BeNull();
    }

    [Fact]
    public async Task Suspend_Company_KeepsViewingReviewingEditingAndRevoking()
    {
        var setup = await SubmittedAsync();
        await SecondPerformerAsync(setup);
        var record = await RecordPathAsync(setup);
        var submission = await LatestAsync();
        var admin = await AdminAsync();
        var company = await CompanyAsync();
        var second = await DatabaseAsync(db => db.Participations
            .Where(p => p.State == ParticipationState.Invited).Select(p => p.Id).SingleAsync());
        await SuspendAsync(admin, company);

        (await setup.Owner.GetAsync($"{record}/pdf")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await setup.Owner.GetAsync($"/productions/{setup.Production}/records.zip")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReviewAsync(setup, record, submission.Id)).StatusCode.Should().NotBe(HttpStatusCode.NotFound);
        (await PostAsync(setup.Owner, $"/companies/{company}/close", "prepare-closure")).Should().NotContain(Refused);
        await setup.Owner.SubmitAsync($"/companies/{company}/close", "cancel-closure", []);
        await setup.Owner.SubmitAsync(setup.Performers, "participations", new() { ["Change.Revoke"] = second.ToString() });
        await ArchiveAsync(setup);

        (await LatestAsync()).ReviewedUtc.Should().NotBeNull();
        (await DatabaseAsync(db => db.Participations.CountAsync(p => p.State == ParticipationState.Revoked))).Should().Be(1);
        (await DatabaseAsync(db => db.Productions.Select(p => p.ArchivedUtc).SingleAsync())).Should().NotBeNull();
    }

    [Fact]
    public async Task Reinstate_Company_MakesUnexpiredLinksWorkAgain()
    {
        var setup = await SubmittedAsync();
        var pending = await SecondPerformerAsync(setup);
        var admin = await AdminAsync();
        var company = await CompanyAsync();
        await SuspendAsync(admin, company);

        (await ReinstateAsync(admin, company)).StatusCode.Should().Be(HttpStatusCode.Found);

        (await HtmlAsync(_app.NewBrowser(), pending)).Should().NotContain("This invitation link is not valid");
        (await HtmlAsync(setup.Owner, $"/companies/{company}")).Should().NotContain("This company is suspended");
        (await DatabaseAsync(db => db.AuditEvents.Select(e => e.Action).ToListAsync()))
            .Should().Contain("company.suspended").And.Contain("company.reinstated");
    }

    [Fact]
    public async Task Suspend_AfterClosureIsPrepared_RefusesConfirmationUntilPreparedAgain()
    {
        var closing = await ClosableAsync();
        await PrepareClosureAsync(closing);
        await DownloadZipAsync(closing);
        var admin = await AdminAsync();
        await SuspendAsync(admin, closing.Org);

        var refused = await ConfirmClosureAsync(closing);
        await closing.Setup.Owner.SubmitAsync(closing.Page, "cancel-closure", []);
        await PrepareClosureAsync(closing);
        await DownloadZipAsync(closing);
        var confirmed = await ConfirmClosureAsync(closing);
        await RestoreAsync(closing.Org);

        refused.Should().NotContain("companies?closed=true");
        confirmed.Should().Contain("companies?closed=true");
        (await DatabaseAsync(db => db.ProducerOrgs.Select(o => o.SuspendedUtc).SingleAsync())).Should().NotBeNull();
    }
}
