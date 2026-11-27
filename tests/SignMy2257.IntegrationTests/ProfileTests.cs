using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Accounts;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Persistence;

namespace SignMy2257.IntegrationTests;

public sealed class ProfileTests : IDisposable
{
    private readonly TestApp _app = new();

    public void Dispose() => _app.Dispose();

    private async Task<Browser> SignedInAsync(string email = "person@example.com")
    {
        var browser = _app.NewBrowser();
        await browser.SignUpAsync(_app, email);
        return browser;
    }

    private static async Task<string> PostAsync(Browser browser, string form, Dictionary<string, string> fields)
    {
        var response = await browser.SubmitAsync("/profile", form, fields);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static string FormFor(string html, string value) =>
        Regex.Match(html, $"id=\"(entry-[0-9a-f]{{32}})-Value\"[^>]*value=\"{Regex.Escape(value)}\"").Groups[1].Value;

    private async Task<T> ServiceAsync<TService, T>(Func<TService, Task<T>> use)
        where TService : notnull
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return await use(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private Task<Guid> UserIdAsync(string email) =>
        ServiceAsync<AppDbContext, Guid>(db => db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync());

    [Theory]
    [InlineData("Email", "first@example.org", "second@example.org", "first@example.org", "second@example.org")]
    [InlineData("Phone", "+1 555 010 0100", "+44 20-7946-0000", "+15550100100", "+442079460000")]
    [InlineData("StageName", "Distinctive Name", "Changed Name", "Distinctive Name", "Changed Name")]
    [InlineData("SocialLink", "handle-one", "handle-two", "handle-one", "handle-two")]
    public async Task Entry_AddChangeAndDelete_IsStoredEncrypted(
        string kind, string added, string changed, string shown, string shownAfter)
    {
        var browser = await SignedInAsync();
        Dictionary<string, string> Fields(string value) => new()
        {
            ["Value"] = value,
            ["Platform"] = "ExampleSite",
            ["Url"] = "https://example.com/handle",
        };

        var html = await PostAsync(browser, $"add-{kind}", Fields(added));

        var form = FormFor(html, shown);
        form.Should().NotBeEmpty();
        (await ServiceAsync<AppDbContext, string>(db => db.ProfileEntries.Select(e => e.ValueProtected).SingleAsync()))
            .Should().NotContain(shown);

        html = await PostAsync(browser, form, Fields(changed));

        FormFor(html, shownAfter).Should().Be(form);
        html.Should().NotContain($"value=\"{shown}\"");

        html = await PostAsync(browser, form, new() { ["Action"] = "delete" });

        html.Should().NotContain(form);
        (await ServiceAsync<AppDbContext, int>(db => db.ProfileEntries.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task Entry_Invalid_IsRefusedAndTheTypedValueKept()
    {
        var browser = await SignedInAsync();

        var html = await PostAsync(browser, "add-Phone", new() { ["Value"] = "555 0100" });

        html.Should().Contain("with its country code").And.Contain("value=\"555 0100\"");
        (await ServiceAsync<AppDbContext, int>(db => db.ProfileEntries.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task Entry_DuplicateOrBeyondTheLimit_IsRefused()
    {
        await SignedInAsync();
        var user = await UserIdAsync("person@example.com");
        Task<Result> Add(string name) => ServiceAsync<ProfileService, Result>(
            p => p.AddAsync(user, ContactKind.StageName, new(name), default));
        for (var i = 0; i < ContactRules.MaxPerKind; i++)
        {
            (await Add($"Name {i}")).Outcome.Should().Be(Outcome.Ok);
        }

        (await Add("NAME 3")).Errors.Single().Message.Should().Contain("already in your profile");
        (await Add("One more")).Errors.Single().Message.Should().Contain("at most 20");
        // Each kind has its own limit.
        (await ServiceAsync<ProfileService, Result>(p => p.AddAsync(user, ContactKind.Email, new("a@example.org"), default)))
            .Outcome.Should().Be(Outcome.Ok);
        // An entry may be saved again with different case without counting as its own duplicate.
        var first = (await ServiceAsync<ProfileService, IReadOnlyList<ProfileItem>>(p => p.ListAsync(user, default)))
            .First(i => i.Kind == ContactKind.StageName);
        (await ServiceAsync<ProfileService, Result>(p => p.UpdateAsync(user, first.Id, new("name 0"), default)))
            .Outcome.Should().Be(Outcome.Ok);
    }

    [Fact]
    public async Task Entry_OfAnotherAccount_CannotBeSeenChangedOrDeleted()
    {
        var owner = await SignedInAsync();
        var html = await PostAsync(owner, "add-StageName", new() { ["Value"] = "Private Name" });
        var form = FormFor(html, "Private Name");
        var other = await SignedInAsync("other@example.com");
        var otherId = await UserIdAsync("other@example.com");
        var entry = await ServiceAsync<AppDbContext, Guid>(db => db.ProfileEntries.Select(e => e.Id).SingleAsync());

        (await (await other.GetAsync("/profile")).Content.ReadAsStringAsync()).Should().NotContain("Private Name");
        (await other.SubmitAsync("/profile", form, new() { ["Action"] = "delete" })).IsSuccessStatusCode.Should().BeFalse();
        (await ServiceAsync<ProfileService, Result>(p => p.UpdateAsync(otherId, entry, new("Taken"), default)))
            .Outcome.Should().Be(Outcome.NotFound);
        (await ServiceAsync<ProfileService, Result>(p => p.DeleteAsync(otherId, entry, default)))
            .Outcome.Should().Be(Outcome.NotFound);
        (await (await owner.GetAsync("/profile")).Content.ReadAsStringAsync()).Should().Contain("Private Name");
    }

    [Fact]
    public async Task OldSecurityAddress_LeadsToTheProfile()
    {
        var response = await (await SignedInAsync()).GetAsync("/account/security");

        response.StatusCode.Should().Be(HttpStatusCode.Found);
        response.Headers.Location!.OriginalString.Should().Be("/profile/security");
    }
}
