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

    /// <summary>Posts a form and returns the page shown next, following the redirect after a change.</summary>
    private static async Task<string> PostAsync(
        Browser browser, string form, Dictionary<string, string> fields, string page = "/profile")
    {
        var response = await browser.SubmitAsync(page, form, fields);
        if (response.StatusCode == HttpStatusCode.Found)
        {
            response = await browser.Client.GetAsync(response.Headers.Location);
        }

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static int Count(string html, string text) => Regex.Matches(html, Regex.Escape(text)).Count;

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

        var html = await PostAsync(browser, $"entry-{kind}", Fields(added));

        html.Should().Contain("Added.").And.Contain($">{shown}</td>");
        var id = await ServiceAsync<AppDbContext, Guid>(db => db.ProfileEntries.Select(e => e.Id).SingleAsync());
        (await ServiceAsync<AppDbContext, string>(db => db.ProfileEntries.Select(e => e.ValueProtected).SingleAsync()))
            .Should().NotContain(shown);
        // The saved value is shown in the grid only; no field holds it until Edit is chosen.
        html.Should().NotContain($"value=\"{shown}\"").And.Contain($"href=\"profile?edit={id}#{kind}\"");
        var editPage = $"/profile?edit={id}";
        var editing = WebUtility.HtmlDecode(await (await browser.GetAsync(editPage)).Content.ReadAsStringAsync());
        Count(editing, $"value=\"{shown}\"").Should().Be(1);
        editing.Should().Contain("Save changes").And.Contain("Cancel");

        var fields = Fields(changed);
        fields["Id"] = id.ToString();
        html = await PostAsync(browser, $"entry-{kind}", fields, editPage);

        html.Should().Contain("Changes saved.").And.Contain($">{shownAfter}</td>").And.NotContain($">{shown}</td>")
            .And.NotContain("Save changes");

        // Delete leads to a confirmation that names the entry; nothing is removed until it is confirmed.
        html.Should().Contain($"href=\"profile?delete={id}#{kind}\"").And.NotContain("cannot be undone");
        var deletePage = $"/profile?delete={id}";
        var asked = WebUtility.HtmlDecode(await (await browser.GetAsync(deletePage)).Content.ReadAsStringAsync());
        asked.Should().Contain("This cannot be undone.").And.Contain("Cancel").And.Contain(shownAfter);
        (await ServiceAsync<AppDbContext, int>(db => db.ProfileEntries.CountAsync())).Should().Be(1);

        html = await PostAsync(browser, $"delete-{kind}", new() { ["Delete"] = id.ToString() }, deletePage);
        // Sending it again, as with the back button, is harmless.
        await PostAsync(browser, $"delete-{kind}", new() { ["Delete"] = id.ToString() }, deletePage);

        html.Should().Contain("Deleted.").And.NotContain(shownAfter + "</td>");
        (await ServiceAsync<AppDbContext, int>(db => db.ProfileEntries.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task Entries_ManyOfOneKind_ShareOneFormAndOneGrid()
    {
        var browser = await SignedInAsync();
        foreach (var name in new[] { "First Name", "Second Name", "Third Name" })
        {
            await PostAsync(browser, "entry-StageName", new() { ["Value"] = name });
        }

        var html = await (await browser.GetAsync("/profile")).Content.ReadAsStringAsync();

        Count(html, "id=\"entry-StageName-Value\"").Should().Be(1);
        Count(html, "<table class=\"grid\"").Should().Be(1);
        Count(html, "href=\"profile?delete=").Should().Be(3);
    }

    [Fact]
    public async Task Entries_EveryKind_AllowsSeveralRecordsPerAccount()
    {
        await SignedInAsync();
        var user = await UserIdAsync("person@example.com");
        (ContactKind Kind, ContactValue Value)[] entries =
        [
            (ContactKind.Email, new("one@example.org")),
            (ContactKind.Email, new("two@example.org")),
            (ContactKind.Phone, new("+15550100100")),
            (ContactKind.Phone, new("+15550100101")),
            // Several accounts on one platform, and one account name on several platforms.
            (ContactKind.SocialLink, new("first", "SiteOne")),
            (ContactKind.SocialLink, new("second", "SiteOne")),
            (ContactKind.SocialLink, new("first", "SiteTwo")),
        ];

        foreach (var (kind, value) in entries)
        {
            (await ServiceAsync<ProfileService, Result>(p => p.AddAsync(user, kind, value, default)))
                .Outcome.Should().Be(Outcome.Ok);
        }

        (await ServiceAsync<ProfileService, IReadOnlyList<ProfileItem>>(p => p.ListAsync(user, default)))
            .Select(i => (i.Kind, i.Value)).Should().BeEquivalentTo(entries);
    }

    [Fact]
    public async Task Entry_Invalid_IsRefusedAndTheTypedValueKept()
    {
        var browser = await SignedInAsync();

        var html = await PostAsync(browser, "entry-Phone", new() { ["Value"] = "555 0100" });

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
        await PostAsync(owner, "entry-StageName", new() { ["Value"] = "Private Name" });
        var entry = await ServiceAsync<AppDbContext, Guid>(db => db.ProfileEntries.Select(e => e.Id).SingleAsync());
        var other = await SignedInAsync("other@example.com");
        var otherId = await UserIdAsync("other@example.com");
        await PostAsync(other, "entry-StageName", new() { ["Value"] = "Their Name" });

        (await (await other.GetAsync($"/profile?edit={entry}")).Content.ReadAsStringAsync())
            .Should().NotContain("Private Name").And.NotContain("Save changes");
        await PostAsync(other, "delete-StageName", new() { ["Delete"] = entry.ToString() });
        (await PostAsync(other, "entry-StageName", new() { ["Id"] = entry.ToString(), ["Value"] = "Taken" }))
            .Should().Contain("That entry no longer exists");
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
