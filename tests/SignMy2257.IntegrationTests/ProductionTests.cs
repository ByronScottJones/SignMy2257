using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Infrastructure.Persistence;

namespace SignMy2257.IntegrationTests;

public sealed class ProductionTests : IDisposable
{
    private const string Location = "Studio 9, Hidden Valley";
    private readonly TestApp _app = new();

    public void Dispose() => _app.Dispose();

    private static Dictionary<string, string> Fields(string title = "First Title") => new()
    {
        ["Input.Title"] = title,
        ["Input.Identifier"] = "EX-1",
        ["Input.OriginalDate"] = DateTime.UtcNow.ToString("yyyy-MM-dd"),
        ["Input.Location"] = Location,
        ["Input.Urls"] = "https://example.com/a\r\n\r\nhttps://example.com/b",
    };

    private async Task<(Browser Owner, string Company, string Production)> CreateAsync()
    {
        var owner = _app.NewBrowser();
        await owner.SignUpAsync(_app, "owner@example.com");
        var company = await owner.CreateCompanyAsync();
        var response = await owner.SubmitAsync($"/companies/{company}/productions/new", "production", Fields());
        response.StatusCode.Should().Be(HttpStatusCode.Found);
        return (owner, company, response.Headers.Location!.OriginalString.Split('?')[0].Split('/')[^1]);
    }

    private static async Task<string> HtmlAsync(Browser browser, string path) =>
        await (await browser.GetAsync(path)).Content.ReadAsStringAsync();

    [Fact]
    public async Task Production_Created_ShowsDetailsDeletionDateAndListEntry()
    {
        var (owner, company, production) = await CreateAsync();

        var page = await HtmlAsync(owner, $"/productions/{production}");
        var list = await HtmlAsync(owner, $"/companies/{company}/productions");

        page.Should().Contain("First Title").And.Contain("Hidden Valley").And.Contain("https://example.com/b")
            .And.Contain(DateTime.UtcNow.AddDays(365).ToString("yyyy-MM-dd")).And.Contain("your responsibility");
        list.Should().Contain("First Title").And.Contain("Active");
    }

    [Fact]
    public async Task Production_Location_IsEncryptedInTheDatabase()
    {
        var (_, _, production) = await CreateAsync();

        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.Productions.AsNoTracking().SingleAsync(p => p.Id == Guid.Parse(production));

        row.LocationProtected.Should().NotContain("Hidden Valley");
    }

    [Fact]
    public async Task Production_Updated_ReplacesUrlsAndRestartsRetention()
    {
        var (owner, _, production) = await CreateAsync();
        await SetLastUpdateAsync(production, DateTime.UtcNow.AddDays(-100));
        var fields = Fields("Renamed Title");
        fields["Input.Urls"] = "https://example.com/c";

        await owner.SubmitAsync($"/productions/{production}", "production", fields);

        var page = await HtmlAsync(owner, $"/productions/{production}");
        page.Should().Contain("Renamed Title").And.Contain("https://example.com/c").And.NotContain("https://example.com/a")
            .And.Contain(DateTime.UtcNow.AddDays(365).ToString("yyyy-MM-dd"));
    }

    [Fact]
    public async Task Production_Invalid_ReportsErrorsAndSavesNothing()
    {
        var (owner, _, production) = await CreateAsync();
        var fields = Fields("");
        fields["Input.Urls"] = "javascript:alert(1)";

        var response = await owner.SubmitAsync($"/productions/{production}", "production", fields);

        (await response.Content.ReadAsStringAsync()).Should()
            .Contain("Production title is required").And.Contain("absolute http or https");
        (await HtmlAsync(owner, $"/productions/{production}")).Should().Contain("First Title");
    }

    [Theory]
    [InlineData("11/27/2026")]
    [InlineData("27.11.2026")]
    [InlineData("2026-1-5")]
    public async Task Production_DateInAnotherFormat_IsRefusedAndKept(string date)
    {
        var (owner, _, production) = await CreateAsync();
        var fields = Fields();
        fields["Input.OriginalDate"] = date;

        var response = await owner.SubmitAsync($"/productions/{production}", "production", fields);

        (await response.Content.ReadAsStringAsync()).Should()
            .Contain("as YYYY-MM-DD").And.Contain($"value=\"{date}\"").And.Contain("placeholder=\"YYYY-MM-DD\"");
    }

    [Fact]
    public async Task Production_Archived_IsReadOnlyAndKeepsItsDeletionDate()
    {
        var (owner, _, production) = await CreateAsync();
        var lastUpdate = DateTime.UtcNow.AddDays(-100);
        await SetLastUpdateAsync(production, lastUpdate);
        var path = $"/productions/{production}";

        await owner.SubmitAsync(path, "archive", []);
        var refused = await owner.SubmitAsync(path, "production", Fields("Changed While Archived"));

        var page = await refused.Content.ReadAsStringAsync();
        page.Should().Contain("Restore the production").And.Contain("Restore production")
            .And.Contain(lastUpdate.AddDays(365).ToString("yyyy-MM-dd"));
        (await HtmlAsync(owner, path)).Should().Contain("First Title");

        await owner.SubmitAsync(path, "archive", []);
        (await HtmlAsync(owner, path)).Should().Contain("Archive production");
    }

    [Fact]
    public async Task Production_Routes_AreClosedToEveryoneOutsideTheCompany()
    {
        var (owner, company, production) = await CreateAsync();
        var outsider = _app.NewBrowser();
        await outsider.SignUpAsync(_app, "outsider@example.com");
        await outsider.CreateCompanyAsync("Other Company");
        var anonymous = _app.NewBrowser();

        foreach (var path in new[]
        {
            $"/productions/{production}",
            $"/companies/{company}/productions",
            $"/companies/{company}/productions/new",
        })
        {
            (await owner.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.OK, path);
            var refused = await outsider.GetAsync(path);
            refused.StatusCode.Should().Be(HttpStatusCode.NotFound, path);
            (await refused.Content.ReadAsStringAsync()).Should().NotContain("First Title");
            (await anonymous.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Found, path);
        }

        // A valid token from another page is reused against the protected handlers.
        var token = Browser.Token(await HtmlAsync(outsider, "/account/security"));
        foreach (var (path, form) in new[]
        {
            ($"/productions/{production}", "production"),
            ($"/productions/{production}", "archive"),
            ($"/companies/{company}/productions/new", "production"),
        })
        {
            var fields = Fields("Hijacked");
            fields["_handler"] = form;
            fields["__RequestVerificationToken"] = token;
            var response = await outsider.Client.PostAsync(path, new FormUrlEncodedContent(fields));
            response.StatusCode.Should().NotBe(HttpStatusCode.Found);
        }

        var list = await HtmlAsync(owner, $"/companies/{company}/productions");
        list.Should().Contain("First Title").And.NotContain("Hijacked").And.NotContain("Archived");
    }

    [Fact]
    public async Task Production_CompanyMember_MayEdit()
    {
        var (owner, company, production) = await CreateAsync();
        await owner.SubmitAsync($"/companies/{company}/members", "invite",
            new() { ["Invite.Email"] = "member@example.com", ["Invite.Role"] = "Member" });
        var join = TestApp.LinkIn(await _app.LatestEmailAsync("member@example.com"));
        var member = _app.NewBrowser();
        await member.SignUpAsync(_app, "member@example.com");
        await member.SubmitAsync(join, "join", []);

        var response = await member.SubmitAsync($"/productions/{production}", "production", Fields("Edited By Member"));

        response.StatusCode.Should().Be(HttpStatusCode.Found);
    }

    [Fact]
    public async Task Production_ConfiguredRetention_SetsTheDeletionDate()
    {
        using var app = new TestApp(settings: new() { ["SignMy2257:RetentionDays"] = "2557" });
        var owner = app.NewBrowser();
        await owner.SignUpAsync(app, "owner@example.com");
        var company = await owner.CreateCompanyAsync();

        await owner.SubmitAsync($"/companies/{company}/productions/new", "production", Fields());

        (await HtmlAsync(owner, $"/companies/{company}/productions")).Should()
            .Contain(DateTime.UtcNow.AddDays(2557).ToString("yyyy-MM-dd"));
    }

    private async Task SetLastUpdateAsync(string production, DateTime utc)
    {
        var id = Guid.Parse(production);
        await using var scope = _app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Productions.Where(p => p.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.LastUpdateUtc, utc));
    }
}
