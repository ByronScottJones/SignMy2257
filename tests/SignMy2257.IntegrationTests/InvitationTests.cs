using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Infrastructure.Persistence;

namespace SignMy2257.IntegrationTests;

public sealed partial class InvitationTests : IDisposable
{
    private const string Invalid = "This invitation link is not valid";
    private const string Label = "Quillon Reference";
    private readonly TestApp _app = new();

    public void Dispose() => _app.Dispose();

    private sealed record Setup(Browser Owner, string Company, string Production, string Page, string Link);

    private async Task<Setup> InviteAsync()
    {
        var owner = _app.NewBrowser();
        await owner.SignUpAsync(_app, "owner@example.com");
        var company = await owner.CreateCompanyAsync();
        var created = await owner.SubmitAsync($"/companies/{company}/productions/new", "production", new()
        {
            ["Input.Title"] = "Invited Title",
            ["Input.OriginalDate"] = DateTime.UtcNow.ToString("yyyy-MM-dd"),
            ["Input.Location"] = "Springfield",
        });
        var production = created.Headers.Location!.OriginalString.Split('?')[0].Split('/')[^1];
        var page = $"/productions/{production}/performers";
        var response = await owner.SubmitAsync(page, "invite-performer", new() { ["Invite.Label"] = Label });
        return new(owner, company, production, page, LinkIn(await response.Content.ReadAsStringAsync()));
    }

    private static string LinkIn(string html) =>
        LinkPattern().Match(html) is { Success: true } match ? match.Groups[1].Value : string.Empty;

    private static async Task<string> HtmlAsync(Browser browser, string path) =>
        await (await browser.GetAsync(path)).Content.ReadAsStringAsync();

    private async Task<string> ParticipationIdAsync(Setup setup) =>
        Regex.Match(await HtmlAsync(setup.Owner, setup.Page), "name=\"Change.Reissue\" value=\"([^\"]+)\"").Groups[1].Value;

    internal static Dictionary<string, string> PerformerFields() => new()
    {
        ["Input.FirstName"] = "Alex",
        ["Input.LastName"] = "Example",
        ["Input.StageName"] = "Stage",
        ["Input.NoOtherNames"] = "true",
        ["Input.DateOfBirth"] = "1990-05-01",
        ["Input.Address.Line1"] = "1 Example Street",
        ["Input.Address.City"] = "Springfield",
        ["Input.Address.Region"] = "OR",
        ["Input.Address.PostalCode"] = "97000",
        ["Input.Address.Country"] = "US",
        ["Input.IdType"] = "Passport",
        ["Input.IdNumber"] = "X1234567",
        ["Input.IdCountry"] = "US",
        ["Input.IdExpiry"] = "2035-01-01",
        ["Input.SocialAccounts"] = "Site, handle, https://example.com/handle",
    };

    [Fact]
    public async Task Invitation_Opened_ShowsProducerAndProductionButNotTheReference()
    {
        var setup = await InviteAsync();

        var html = await HtmlAsync(_app.NewBrowser(), setup.Link);

        html.Should().Contain("Example Studios").And.Contain("742 Distinctive Lane").And.Contain("Invited Title")
            .And.Contain("Co-producers added later").And.NotContain(Label);
    }

    [Fact]
    public async Task Invitation_Link_IsShownOnceAndOnlyItsHashIsStored()
    {
        var setup = await InviteAsync();
        var token = setup.Link.Split('/')[^1];

        (await HtmlAsync(setup.Owner, setup.Page)).Should().Contain(Label).And.NotContain(token);
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Invitations.AsNoTracking().SingleAsync()).TokenHash.Should().NotContain(token);
        (await db.Participations.AsNoTracking().SingleAsync()).LabelProtected.Should().NotContain("Quillon");
        await _app.NewBrowser().GetAsync(setup.Link);
        _app.Logs.Lines.Should().NotContain(line => line.Contains(token) || line.Contains("Quillon"));
    }

    [Fact]
    public async Task Invitation_Reissued_ReplacesTheOldLink()
    {
        var setup = await InviteAsync();

        var response = await setup.Owner.SubmitAsync(setup.Page, "participations",
            new() { ["Change.Reissue"] = await ParticipationIdAsync(setup) });
        var replacement = LinkIn(await response.Content.ReadAsStringAsync());

        replacement.Should().NotBeEmpty().And.NotBe(setup.Link);
        (await HtmlAsync(_app.NewBrowser(), setup.Link)).Should().Contain(Invalid);
        (await HtmlAsync(_app.NewBrowser(), replacement)).Should().Contain("Invited Title");
    }

    [Fact]
    public async Task Invitation_Revoked_StopsWorking()
    {
        var setup = await InviteAsync();

        await setup.Owner.SubmitAsync(setup.Page, "participations",
            new() { ["Change.Revoke"] = await ParticipationIdAsync(setup) });

        (await HtmlAsync(_app.NewBrowser(), setup.Link)).Should().Contain(Invalid).And.NotContain("Invited Title");
        (await HtmlAsync(setup.Owner, setup.Page)).Should().Contain("Revoked");
    }

    [Fact]
    public async Task Invitation_Expired_StopsWorkingAndCanBeReissued()
    {
        var setup = await InviteAsync();
        await using (var scope = _app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Invitations
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.ExpiresUtc, DateTime.UtcNow.AddSeconds(-1)));
        }

        (await HtmlAsync(_app.NewBrowser(), setup.Link)).Should().Contain(Invalid);
        (await HtmlAsync(setup.Owner, setup.Page)).Should().Contain("(expired)").And.Contain("Change.Reissue");
    }

    [Fact]
    public async Task Invitation_ArchivedProduction_DoesNotWorkUntilRestored()
    {
        var setup = await InviteAsync();
        await setup.Owner.SubmitAsync($"/productions/{setup.Production}", "archive", []);

        (await HtmlAsync(_app.NewBrowser(), setup.Link)).Should().Contain(Invalid);
        (await HtmlAsync(setup.Owner, setup.Page)).Should().NotContain("Create invitation link");

        await setup.Owner.SubmitAsync($"/productions/{setup.Production}", "archive", []);
        (await HtmlAsync(_app.NewBrowser(), setup.Link)).Should().Contain("Invited Title");
    }

    [Fact]
    public async Task Invitation_SameReferenceTwice_IsRefused()
    {
        var setup = await InviteAsync();

        var response = await setup.Owner.SubmitAsync(setup.Page, "invite-performer",
            new() { ["Invite.Label"] = Label.ToUpperInvariant() });

        var html = await response.Content.ReadAsStringAsync();
        html.Should().Contain("already listed");
        LinkIn(html).Should().BeEmpty();
    }

    [Fact]
    public async Task Invitation_UnknownToken_ShowsTheSameMessage() =>
        (await HtmlAsync(_app.NewBrowser(), "/invite/not-a-token")).Should().Contain(Invalid);

    [Fact]
    public async Task Performers_Page_IsClosedToOutsidersAndForeignIdentifiersAreRefused()
    {
        var setup = await InviteAsync();
        var participation = await ParticipationIdAsync(setup);
        var outsider = _app.NewBrowser();
        await outsider.SignUpAsync(_app, "outsider@example.com");
        var company = await outsider.CreateCompanyAsync("Other Company");
        var created = await outsider.SubmitAsync($"/companies/{company}/productions/new", "production", new()
        {
            ["Input.Title"] = "Other Title",
            ["Input.OriginalDate"] = DateTime.UtcNow.ToString("yyyy-MM-dd"),
            ["Input.Location"] = "Elsewhere",
        });
        var own = created.Headers.Location!.OriginalString.Split('?')[0];

        (await outsider.GetAsync(setup.Page)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _app.NewBrowser().GetAsync(setup.Page)).StatusCode.Should().Be(HttpStatusCode.Found);

        // Naming another company's performer on the outsider's own production changes nothing.
        await outsider.SubmitAsync($"{own}/performers", "invite-performer", new() { ["Invite.Label"] = "Mine" });
        await outsider.SubmitAsync($"{own}/performers", "participations", new() { ["Change.Revoke"] = participation });

        (await HtmlAsync(_app.NewBrowser(), setup.Link)).Should().Contain("Invited Title");
    }

    [Fact]
    public async Task PerformerForm_Valid_PassesWithoutSavingAnything()
    {
        var setup = await InviteAsync();

        var performer = _app.NewBrowser();
        foreach (var kind in new[] { "IdFront", "Face" })
        {
            await performer.SubmitFilesAsync($"{setup.Link}/photos/{kind}", "upload", [], ("photo", TestImages.Jpeg(1200, 800)));
        }

        var response = await performer.SubmitAsync($"{setup.Link}/details", "performer", PerformerFields());

        (await response.Content.ReadAsStringAsync()).Should().Contain("passed the checks").And.Contain("nothing was sent");
        (await HtmlAsync(setup.Owner, setup.Page)).Should().Contain("Invited").And.NotContain("Submitted");
        _app.Logs.Lines.Should().NotContain(line => line.Contains("X1234567") || line.Contains("1990-05-01"));
    }

    [Fact]
    public async Task PerformerForm_Underage_IsRefusedAndKeepsTheEntries()
    {
        var setup = await InviteAsync();
        var fields = PerformerFields();
        fields["Input.DateOfBirth"] = DateTime.UtcNow.AddYears(-17).ToString("yyyy-MM-dd");

        var response = await _app.NewBrowser().SubmitAsync($"{setup.Link}/details", "performer", fields);

        var html = await response.Content.ReadAsStringAsync();
        html.Should().Contain("at least 18").And.Contain("value=\"X1234567\"").And.NotContain("passed the checks");
        html.Should().MatchRegex("name=\"Input.NoOtherNames\"[^>]*checked");
    }

    [GeneratedRegex("id=\"invitation-link\" value=\"https://signmy.example.com(/invite/[^\"]+)\"")]
    private static partial Regex LinkPattern();
}
