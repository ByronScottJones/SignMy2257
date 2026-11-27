using System.Net;

namespace SignMy2257.IntegrationTests;

public sealed class CompanyTests : IDisposable
{
    private readonly TestApp _app = new();

    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task Company_Created_ShowsSavedDetailsToOwner()
    {
        var owner = _app.NewBrowser();
        await owner.SignUpAsync(_app, "owner@example.com");

        var id = await owner.CreateCompanyAsync();

        var html = await (await owner.GetAsync($"/companies/{id}")).Content.ReadAsStringAsync();
        html.Should().Contain("Example Studios").And.Contain("742 Distinctive Lane");
    }

    [Fact]
    public async Task Company_PostOfficeBox_IsRejected()
    {
        var owner = _app.NewBrowser();
        await owner.SignUpAsync(_app, "owner@example.com");
        var fields = Browser.CompanyFields();
        fields["Input.Address.Line1"] = "PO Box 9";

        var response = await owner.SubmitAsync("/companies/new", "company", fields);

        (await response.Content.ReadAsStringAsync()).Should().Contain("not a PO box");
    }

    [Fact]
    public async Task Routes_ForEveryRole_AllowOnlyWhatTheRoleMay()
    {
        var owner = _app.NewBrowser();
        await owner.SignUpAsync(_app, "owner@example.com");
        var id = await owner.CreateCompanyAsync();
        await owner.SubmitAsync($"/companies/{id}/members", "invite",
            new() { ["Invite.Email"] = "member@example.com", ["Invite.Role"] = "Member" });
        var join = TestApp.LinkIn(await _app.LatestEmailAsync("member@example.com"));

        // An outsider holding the link cannot use it: it names another address.
        var outsider = _app.NewBrowser();
        await outsider.SignUpAsync(_app, "outsider@example.com");
        await outsider.CreateCompanyAsync("Other Company");
        await outsider.SubmitAsync(join, "join", []);

        var member = _app.NewBrowser();
        await member.SignUpAsync(_app, "member@example.com");
        (await member.SubmitAsync(join, "join", [])).StatusCode.Should().Be(HttpStatusCode.Found);

        var anonymous = _app.NewBrowser();
        var expected = new (Browser Who, string Path, HttpStatusCode Status)[]
        {
            (owner, $"/companies/{id}", HttpStatusCode.OK),
            (owner, $"/companies/{id}/members", HttpStatusCode.OK),
            (member, $"/companies/{id}", HttpStatusCode.OK),
            (member, $"/companies/{id}/members", HttpStatusCode.NotFound),
            (outsider, $"/companies/{id}", HttpStatusCode.NotFound),
            (outsider, $"/companies/{id}/members", HttpStatusCode.NotFound),
            (outsider, $"/companies/{Guid.NewGuid()}", HttpStatusCode.NotFound),
            (anonymous, $"/companies/{id}", HttpStatusCode.Found),
            (anonymous, $"/companies/{id}/members", HttpStatusCode.Found),
            (anonymous, "/companies", HttpStatusCode.Found),
            (anonymous, "/account/security", HttpStatusCode.Found),
            (anonymous, "/admin", HttpStatusCode.Found),
        };
        foreach (var (who, path, status) in expected)
        {
            (await who.GetAsync(path)).StatusCode.Should().Be(status, "requesting {0}", path);
        }

        (await (await outsider.GetAsync("/companies")).Content.ReadAsStringAsync()).Should().NotContain("Example Studios");
        (await (await outsider.GetAsync($"/companies/{id}")).Content.ReadAsStringAsync())
            .Should().NotContain("Distinctive Lane");
    }

    [Theory]
    [InlineData("member@example.com")]
    [InlineData("outsider@example.com")]
    public async Task Writes_ByNonOwner_ChangeNothing(string actor)
    {
        var owner = _app.NewBrowser();
        await owner.SignUpAsync(_app, "owner@example.com");
        var id = await owner.CreateCompanyAsync();
        var other = _app.NewBrowser();
        await other.SignUpAsync(_app, actor);
        if (actor.StartsWith("member"))
        {
            await owner.SubmitAsync($"/companies/{id}/members", "invite",
                new() { ["Invite.Email"] = actor, ["Invite.Role"] = "Member" });
            await other.SubmitAsync(TestApp.LinkIn(await _app.LatestEmailAsync(actor)), "join", []);
        }

        // A valid token from another page is reused against the protected form handlers.
        var token = Browser.Token(await (await other.GetAsync("/account/security")).Content.ReadAsStringAsync());
        foreach (var (path, form) in new[] { ($"/companies/{id}", "company"), ($"/companies/{id}/members", "invite") })
        {
            var fields = Browser.CompanyFields("Hijacked");
            fields["Invite.Email"] = "evil@example.com";
            fields["Invite.Role"] = "Owner";
            fields["_handler"] = form;
            fields["__RequestVerificationToken"] = token;
            var response = await other.Client.PostAsync(path, new FormUrlEncodedContent(fields));
            response.StatusCode.Should().NotBe(HttpStatusCode.Found);
        }

        var html = await (await owner.GetAsync($"/companies/{id}")).Content.ReadAsStringAsync();
        html.Should().Contain("Example Studios").And.NotContain("Hijacked");
        await _app.LatestEmailAsync("owner@example.com");
        _app.Email.Sent.Should().NotContain(m => m.To == "evil@example.com");
    }

    [Fact]
    public async Task Members_LastOwner_CannotBeRemoved()
    {
        var owner = _app.NewBrowser();
        await owner.SignUpAsync(_app, "owner@example.com");
        var id = await owner.CreateCompanyAsync();
        var html = await (await owner.GetAsync($"/companies/{id}/members")).Content.ReadAsStringAsync();
        var userId = System.Text.RegularExpressions.Regex.Match(html, "name=\"Change.Remove\" value=\"([^\"]+)\"").Groups[1].Value;

        var response = await owner.SubmitAsync($"/companies/{id}/members", "members", new() { ["Change.Remove"] = userId });

        (await response.Content.ReadAsStringAsync()).Should().Contain("at least one owner");
    }

    [Fact]
    public async Task Invite_FourthInOneDay_IsRefused()
    {
        var owner = _app.NewBrowser();
        await owner.SignUpAsync(_app, "owner@example.com");
        var id = await owner.CreateCompanyAsync();
        var fields = new Dictionary<string, string> { ["Invite.Email"] = "busy@example.com", ["Invite.Role"] = "Member" };
        for (var i = 0; i < 3; i++)
        {
            await owner.SubmitAsync($"/companies/{id}/members", "invite", fields);
        }

        var response = await owner.SubmitAsync($"/companies/{id}/members", "invite", fields);

        (await response.Content.ReadAsStringAsync()).Should().Contain("most invitations allowed");
    }
}
