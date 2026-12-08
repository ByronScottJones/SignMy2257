using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Productions;
using Xunit;

namespace SignMy2257.IntegrationTests;

public sealed partial class SubmissionTests
{
    private const string Partner = "partner@example.com";
    private const string PartnerCompany = "Partner Pictures";

    private sealed record CoSetup(Setup Setup, Browser Partner, string Company)
    {
        public string Production => $"/productions/{Setup.Production}";
        public string Producers => $"{Production}/producers";
    }

    private static async Task<(string Page, string Link)> InviteCoProducerAsync(Setup setup, string email = Partner)
    {
        var page = await PostAsync(setup.Owner, $"/productions/{setup.Production}/producers", "invite-co-producer",
            new() { ["Invite.Email"] = email });
        return (page, Regex.Match(page, "value=\"https://signmy.example.com(/co-producer/[^\"]+)\"").Groups[1].Value);
    }

    private static Task<HttpResponseMessage> AcceptAsync(Browser browser, string link, string company) =>
        browser.SubmitAsync(link, "accept-co-producer", new() { ["Accept.Company"] = company });

    /// <summary>A submitted record whose production a second company has joined.</summary>
    private async Task<CoSetup> CoProducedAsync()
    {
        var setup = await SubmittedAsync();
        var partner = _app.NewBrowser();
        await partner.SignUpAsync(_app, Partner);
        var company = await partner.CreateCompanyAsync(PartnerCompany);
        var (_, link) = await InviteCoProducerAsync(setup);
        (await AcceptAsync(partner, link, company)).StatusCode.Should().Be(HttpStatusCode.Found);
        return new(setup, partner, company);
    }

    private Task<int> CoProducerCountAsync() =>
        DatabaseAsync(db => db.ProductionProducers.CountAsync(p => p.Role == ProducerRole.CoProducer));

    /// <summary>A signed-in member, not an owner, of the given company.</summary>
    private async Task<Browser> MemberOfAsync(Browser owner, string company, string email)
    {
        await PostAsync(owner, $"/companies/{company}/members", "invite", new()
        {
            ["Invite.Email"] = email,
            ["Invite.Role"] = nameof(OrgRole.Member),
        });
        await DeliverAsync();
        var member = _app.NewBrowser();
        await member.SignUpAsync(_app, email);
        var join = TestApp.LinkIn(_app.Email.Sent.Last(m => m.To == email && m.Body.Contains("/join/")));
        (await member.SubmitAsync(join, "join", [])).StatusCode.Should().Be(HttpStatusCode.Found);
        return member;
    }

    [Fact]
    public async Task CoProducer_Invited_IsEmailedAFreeInvitationNamingNoPerformer()
    {
        var setup = await SubmittedAsync();

        var (page, link) = await InviteCoProducerAsync(setup);
        await DeliverAsync();

        link.Should().NotBeEmpty();
        page.Should().Contain("queued for email");
        var email = SentTo(Partner).Should().ContainSingle().Which;
        email.Body.Should().Contain("Example Studios").And.Contain("Signed Title").And.Contain(link)
            .And.Contain("/opt-out/").And.NotContain("Łukasz").And.NotContain("Performer One");
        MessagePolicy.ProducerInitiated.Should().NotContain(MessagePolicy.CoProducerInvitation);
        (await DatabaseAsync(db => db.CoProducerInvitations.Select(i => i.TokenHash).SingleAsync()))
            .Should().NotContain(link.Split('/')[^1]);
    }

    [Fact]
    public async Task CoProducer_Accepting_GivesReadAccessAndRestartsRetention()
    {
        var setup = await SubmittedAsync();
        var partner = _app.NewBrowser();
        await partner.SignUpAsync(_app, Partner);
        var company = await partner.CreateCompanyAsync(PartnerCompany);
        var (_, link) = await InviteCoProducerAsync(setup);
        await DatabaseAsync(db => db.Productions.ExecuteUpdateAsync(
            s => s.SetProperty(p => p.LastUpdateUtc, DateTime.UtcNow.AddDays(-100))));
        var record = await RecordPathAsync(setup);

        var before = await partner.GetAsync(record);
        var offer = await HtmlAsync(partner, link);
        var accepted = await AcceptAsync(partner, link, company);
        var again = await HtmlAsync(partner, link);

        before.StatusCode.Should().Be(HttpStatusCode.NotFound);
        offer.Should().Contain("Example Studios").And.Contain(PartnerCompany);
        accepted.Location().OriginalString.Should().EndWith($"/productions/{setup.Production}");
        again.Should().Contain("not valid for your account");
        (await DatabaseAsync(db => db.Productions.Select(p => p.LastUpdateUtc).SingleAsync()))
            .Should().BeAfter(DateTime.UtcNow.AddMinutes(-5));
        (await HtmlAsync(partner, $"/companies/{company}/productions")).Should()
            .Contain("Signed Title").And.Contain("<td data-label=\"Role\">Co-producer</td>");
    }

    [Theory]
    [InlineData("")]
    [InlineData("/performers")]
    [InlineData("/producers")]
    [InlineData("/records.zip")]
    [InlineData("record")]
    [InlineData("record/pdf")]
    [InlineData("record/documents/IdFront")]
    public async Task CoProducer_Reading_IsAllowedUntilRemoved(string route)
    {
        var co = await CoProducedAsync();
        var path = route.StartsWith("record", StringComparison.Ordinal)
            ? await RecordPathAsync(co.Setup) + route["record".Length..]
            : co.Production + route;

        var allowed = await co.Partner.GetAsync(path);
        await PostAsync(co.Setup.Owner, co.Producers, "co-producers", new() { ["Change.Remove"] = co.Company });
        var refused = await co.Partner.GetAsync(path);

        allowed.StatusCode.Should().Be(HttpStatusCode.OK);
        refused.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CoProducer_Pages_OfferNoChanges()
    {
        var co = await CoProducedAsync();

        var production = await HtmlAsync(co.Partner, co.Production);
        var performers = await HtmlAsync(co.Partner, co.Setup.Performers);
        var record = await HtmlAsync(co.Partner, await RecordPathAsync(co.Setup));
        var producers = await HtmlAsync(co.Partner, co.Producers);

        production.Should().Contain("Your company is a co-producer").And.Contain("<fieldset disabled")
            .And.Contain($"/companies/{co.Company}/productions").And.NotContain("Delete this production");
        performers.Should().Contain("Performer One").And.NotContain("Invite a performer").And.NotContain("Change.");
        record.Should().NotContain("Mark reviewed").And.NotContain("Request resubmission");
        producers.Should().Contain("Change.Remove").And.Contain(">Leave<")
            .And.NotContain("Invite a co-producer").And.NotContain("Unused invitations");
        (await co.Partner.GetAsync($"{co.Production}/delete")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CoProducer_ChangingData_IsRefused()
    {
        var co = await CoProducedAsync();
        var userId = await DatabaseAsync(db => db.Users.Where(u => u.Email == Partner).Select(u => u.Id).SingleAsync());
        var production = Guid.Parse(co.Setup.Production);
        var participation = await DatabaseAsync(db => db.Participations.Select(p => p.Id).SingleAsync());
        var submission = await DatabaseAsync(db => db.Submissions.Select(s => s.Id).SingleAsync());
        var primary = await DatabaseAsync(db => db.ProductionProducers
            .Where(p => p.Role == ProducerRole.Primary).Select(p => p.OrgId).SingleAsync());

        var outcomes = new[]
        {
            (await ServiceAsync<ProductionService, Infrastructure.Companies.Result>(s => s.UpdateAsync(
                userId, production, new ProductionDetails(), CancellationToken.None))).Outcome,
            (await ServiceAsync<ProductionService, Infrastructure.Companies.Result>(s => s.SetArchivedAsync(
                userId, production, true, CancellationToken.None))).Outcome,
            (await ServiceAsync<InvitationService, InvitationResult>(s => s.CreateAsync(
                userId, production, "Mine", null, CancellationToken.None))).Result.Outcome,
            (await ServiceAsync<InvitationService, InvitationResult>(s => s.RevokeAsync(
                userId, production, participation, CancellationToken.None))).Result.Outcome,
            (await ServiceAsync<ReviewService, Infrastructure.Companies.Result>(s => s.MarkReviewedAsync(
                userId, production, participation, submission, CancellationToken.None))).Outcome,
            (await ServiceAsync<CoProducerService, CoProducerInviteResult>(s => s.InviteAsync(
                userId, production, "third@example.com", CancellationToken.None))).Result.Outcome,
            (await ServiceAsync<CoProducerService, Infrastructure.Companies.Result>(s => s.RemoveAsync(
                userId, production, primary, CancellationToken.None))).Outcome,
        };

        outcomes.Should().AllBeEquivalentTo(Infrastructure.Companies.Outcome.NotFound);
        (await DatabaseAsync(db => db.CoProducerInvitations.CountAsync())).Should().Be(1);
    }

    [Fact]
    public async Task CoProducer_SeesNoOtherProductionOfThePrimary()
    {
        var co = await CoProducedAsync();
        var primary = await CompanyIdAsync("Example Studios");
        var other = await co.Setup.Owner.SubmitAsync($"/companies/{primary}/productions/new", "production", new()
        {
            ["Input.Title"] = "Other Title",
            ["Input.OriginalDate"] = DateTime.UtcNow.ToString("yyyy-MM-dd"),
            ["Input.Location"] = "Elsewhere",
        });

        var page = await co.Partner.GetAsync(other.Location().OriginalString.Split('?')[0]);
        var list = await co.Partner.GetAsync($"/companies/{primary}/productions");

        page.StatusCode.Should().Be(HttpStatusCode.NotFound);
        list.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private async Task<Guid> CompanyIdAsync(string name) =>
        await DatabaseAsync(db => db.ProducerOrgs.Where(o => o.LegalName == name).Select(o => o.Id).SingleAsync());

    [Fact]
    public async Task CoProducer_NewlyAdded_IsNamedToSignersWithoutMarkingEarlierRecordsChanged()
    {
        var co = await CoProducedAsync();
        var link = ShownLink(await InviteAsync(co.Setup, "Second", ""));

        var signing = await HtmlAsync(_app.NewBrowser(), link);
        var performers = await HtmlAsync(co.Setup.Owner, co.Setup.Performers);

        signing.Should().Contain(PartnerCompany).And.Contain("Example Studios");
        performers.Should().NotContain("Details changed since signing");
    }

    [Fact]
    public async Task CoProducerInvitation_ByAMemberOfThePrimary_IsRefused()
    {
        var setup = await SubmittedAsync();
        var member = await MemberOfAsync(setup.Owner, (await CompanyAsync()).ToString(), "member@example.com");
        var path = $"/productions/{setup.Production}/producers";

        var page = await HtmlAsync(member, path);
        var userId = await DatabaseAsync(db => db.Users.Where(u => u.Email == "member@example.com")
            .Select(u => u.Id).SingleAsync());
        var result = await ServiceAsync<CoProducerService, CoProducerInviteResult>(s => s.InviteAsync(
            userId, Guid.Parse(setup.Production), Partner, CancellationToken.None));

        page.Should().NotContain("Invite a co-producer");
        result.Result.Outcome.Should().Be(Infrastructure.Companies.Outcome.NotFound);
    }

    [Fact]
    public async Task CoProducerInvitation_ForAnotherAddressOrAMember_CannotBeAccepted()
    {
        var setup = await SubmittedAsync();
        var partner = _app.NewBrowser();
        await partner.SignUpAsync(_app, Partner);
        var company = await partner.CreateCompanyAsync(PartnerCompany);
        var (_, link) = await InviteCoProducerAsync(setup, "someone@example.com");

        var wrongAddress = await HtmlAsync(partner, link);
        var staff = await MemberOfAsync(partner, company, "someone@example.com");
        var memberOffer = await HtmlAsync(staff, link);
        var memberAccept = await staff.SubmitAsync(link, "accept-co-producer", new() { ["Accept.Company"] = company });
        var userId = await DatabaseAsync(db => db.Users.Where(u => u.Email == "someone@example.com")
            .Select(u => u.Id).SingleAsync());
        var forced = await ServiceAsync<CoProducerService, Infrastructure.Companies.Result>(s => s.AcceptAsync(
            userId, link.Split('/')[^1], Guid.Parse(company), CancellationToken.None));

        wrongAddress.Should().Contain("not valid for your account");
        memberOffer.Should().Contain("Only a company owner can accept");
        memberAccept.StatusCode.Should().NotBe(HttpStatusCode.Found);
        forced.Outcome.Should().Be(Infrastructure.Companies.Outcome.NotFound);
        (await CoProducerCountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData("withdrawn")]
    [InlineData("replaced")]
    [InlineData("expired")]
    [InlineData("archived")]
    [InlineData("suspended")]
    public async Task CoProducerInvitation_NoLongerLive_CannotBeAcceptedOrSent(string reason)
    {
        var setup = await SubmittedAsync();
        var partner = _app.NewBrowser();
        await partner.SignUpAsync(_app, Partner);
        await partner.CreateCompanyAsync(PartnerCompany);
        var primary = await CompanyIdAsync("Example Studios");
        var path = $"/productions/{setup.Production}/producers";
        // Creating the administrator delivers queued mail, so it comes first.
        var admin = reason == "suspended" ? await AdminAsync() : null;
        var (_, link) = await InviteCoProducerAsync(setup);

        switch (reason)
        {
            case "withdrawn":
                var id = await DatabaseAsync(db => db.CoProducerInvitations.Select(i => i.Id).SingleAsync());
                await PostAsync(setup.Owner, path, "co-producer-invitations", new() { ["Pending.Withdraw"] = id.ToString() });
                break;
            case "replaced":
                await InviteCoProducerAsync(setup);
                break;
            case "expired":
                await DatabaseAsync(db => db.CoProducerInvitations.ExecuteUpdateAsync(
                    s => s.SetProperty(i => i.ExpiresUtc, DateTime.UtcNow.AddMinutes(-1))));
                break;
            case "archived":
                await PostAsync(setup.Owner, $"/productions/{setup.Production}", "archive");
                break;
            default:
                // This case creates the administrator first.
                await SuspendAsync(admin!, primary);
                break;
        }

        await DeliverAsync();

        (await HtmlAsync(partner, link)).Should().Contain("not valid for your account");
        SentTo(Partner).Count(m => m.Body.Contains(link)).Should().Be(reason == "expired" ? 1 : 0);
    }

    [Fact]
    public async Task CoProducerInvitation_PastTheDailyLimit_IsRefused()
    {
        var setup = await SubmittedAsync();
        for (var i = 0; i < 3; i++)
        {
            await InviteCoProducerAsync(setup);
        }

        var (page, link) = await InviteCoProducerAsync(setup);

        page.Should().Contain("most invitations allowed in 24 hours");
        link.Should().BeEmpty();
    }

    [Fact]
    public async Task CoProducerInvitation_PastTheUnusedLimit_IsRefused()
    {
        var setup = await SubmittedAsync();
        for (var i = 0; i < 10; i++)
        {
            await InviteCoProducerAsync(setup, $"partner{i}@example.com");
        }

        var (page, _) = await InviteCoProducerAsync(setup);

        page.Should().Contain("10 unused co-producer invitations");
    }

    [Fact]
    public async Task CoProducerInvitation_ToAnOptedOutAddress_ShowsTheLinkOnly()
    {
        var setup = await SubmittedAsync();
        await InviteCoProducerAsync(setup);
        await DeliverAsync();
        var path = Regex.Match(SentTo(Partner).Single().Body, "/opt-out/[^\\s]+").Value;
        await ConfirmOptOutAsync(_app.NewBrowser(), path);

        var (page, link) = await InviteCoProducerAsync(setup);

        page.Should().Contain("opted out of messages");
        link.Should().NotBeEmpty();
        (await LoggedAsync(MessagePolicy.CoProducerInvitation)).Should().ContainSingle();
    }

    [Fact]
    public async Task CoProducer_Leaving_TellsThePrimaryOwnersAndRestartsRetention()
    {
        var co = await CoProducedAsync();
        await DatabaseAsync(db => db.Productions.ExecuteUpdateAsync(
            s => s.SetProperty(p => p.LastUpdateUtc, DateTime.UtcNow.AddDays(-100))));

        var response = await co.Partner.SubmitAsync(co.Producers, "co-producers", new() { ["Change.Remove"] = co.Company });
        await DeliverAsync();

        response.Location().OriginalString.Should().EndWith($"/companies/{co.Company}/productions?left=true");
        SentTo(Owner).Should().ContainSingle(m => m.Subject.Contains("co-producer left"))
            .Which.Body.Should().StartWith($"{PartnerCompany} is no longer a co-producer of Signed Title.");
        (await CoProducerCountAsync()).Should().Be(0);
        (await DatabaseAsync(db => db.Productions.Select(p => p.LastUpdateUtc).SingleAsync()))
            .Should().BeAfter(DateTime.UtcNow.AddMinutes(-5));
    }

    [Fact]
    public async Task CoProducer_Removed_SendsNoNotice()
    {
        var co = await CoProducedAsync();

        await PostAsync(co.Setup.Owner, co.Producers, "co-producers", new() { ["Change.Remove"] = co.Company });
        await DeliverAsync();

        (await CoProducerCountAsync()).Should().Be(0);
        (await LoggedAsync(MessagePolicy.CoProducerLeft)).Should().BeEmpty();
    }

    [Fact]
    public async Task AccountDeletion_RemovesCoProducerInvitationsToTheAddress()
    {
        var setup = await SubmittedAsync();
        await InviteCoProducerAsync(setup);
        var partner = _app.NewBrowser();
        await partner.SignUpAsync(_app, Partner);

        await partner.SubmitAsync("/profile/security", "delete-account", new() { ["Delete.DeletePassword"] = Browser.Password });

        (await DatabaseAsync(db => db.CoProducerInvitations.CountAsync())).Should().Be(0);
    }
}
