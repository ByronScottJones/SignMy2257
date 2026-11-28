using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Productions;

namespace SignMy2257.IntegrationTests;

public sealed partial class PerformerAccountTests : IDisposable
{
    private readonly TestApp _app = new();
    private readonly byte[] _photo = TestImages.Jpeg(1200, 800);

    public void Dispose() => _app.Dispose();

    private async Task<(Browser Owner, string Performers)> ProductionAsync(string email = "owner@example.com")
    {
        var owner = _app.NewBrowser();
        await owner.SignUpAsync(_app, email);
        var company = await owner.CreateCompanyAsync();
        var created = await owner.SubmitAsync($"/companies/{company}/productions/new", "production", new()
        {
            ["Input.Title"] = "Account Title",
            ["Input.OriginalDate"] = DateTime.UtcNow.ToString("yyyy-MM-dd"),
            ["Input.Location"] = "Springfield",
        });
        return (owner, created.Headers.Location!.OriginalString.Split('?')[0] + "/performers");
    }

    private static async Task<string> InviteAsync(Browser owner, string performers, string label)
    {
        var response = await owner.SubmitAsync(performers, "invite-performer", new() { ["Invite.Label"] = label });
        return Regex.Match(await response.Content.ReadAsStringAsync(),
            "value=\"https://signmy.example.com(/invite/[^\"]+)\"").Groups[1].Value;
    }

    private async Task<Browser> PerformerAsync(string email = "performer@example.com")
    {
        var performer = _app.NewBrowser();
        await performer.SignUpAsync(_app, email);
        return performer;
    }

    private async Task SaveAsync(Browser performer, string kind) =>
        (await performer.SubmitFilesAsync("/profile/saved", $"save-{kind}", [], ("photo", _photo))).EnsureSuccessStatusCode();

    private static async Task<string> HtmlAsync(Browser browser, string path) =>
        await (await browser.GetAsync(path)).Content.ReadAsStringAsync();

    private static Task<HttpResponseMessage> ApplyAsync(Browser browser, string link, string kind) =>
        browser.SubmitAsync($"{link}/photos/{kind}", "apply", []);

    private static async Task SubmitAsync(Browser performer, string link, bool saveDetails)
    {
        var fields = InvitationTests.PerformerFields();
        fields["Input.AcceptDataHandling"] = "true";
        fields["Input.Attest"] = "true";
        fields["Input.Signature"] = TestSignatures.DataUrl(TestSignatures.Draw());
        if (saveDetails)
        {
            fields["Input.SaveDetails"] = "true";
        }

        (await Signing.SubmitAsync(performer, link, fields)).StatusCode.Should().Be(HttpStatusCode.Found);
    }

    private async Task<T> DatabaseAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private string[] StoredFiles()
    {
        var path = Path.Combine(_app.Volume.DataPath, "files");
        return Directory.Exists(path) ? Directory.GetFiles(path, "*", SearchOption.AllDirectories) : [];
    }

    [Theory]
    [InlineData("/me")]
    [InlineData("/profile")]
    [InlineData("/profile/saved")]
    [InlineData("/profile/security")]
    [InlineData("/me/images/Face")]
    [InlineData("/me/records/0b0f3c52-6a0e-4c43-9a39-1c7c7a1b9a10/pdf")]
    public async Task MyRecords_SignedOut_RedirectsToSignIn(string path)
    {
        var response = await _app.NewBrowser().GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.Found);
        response.Headers.Location!.OriginalString.Should().Contain("/account/login");
    }

    [Fact]
    public async Task SavedImage_UploadReplaceAndDelete_KeepsOneEncryptedFileForItsOwnerOnly()
    {
        var performer = await PerformerAsync();
        var other = await PerformerAsync("other@example.com");

        await SaveAsync(performer, "Face");
        await SaveAsync(performer, "Face");

        StoredFiles().Should().ContainSingle().Which.Should().Match(path => File.ReadAllBytes(path)[0] != 0xff);
        (await performer.GetAsync("/me/images/Face")).Content.Headers.ContentType!.MediaType.Should().Be("image/jpeg");
        (await other.GetAsync("/me/images/Face")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await HtmlAsync(other, "/profile/saved")).Should().NotContain("me/images/Face");

        (await performer.SubmitAsync("/profile/saved", "delete-Face", [])).EnsureSuccessStatusCode();

        StoredFiles().Should().BeEmpty();
        (await DatabaseAsync(db => db.SavedImages.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task SavedImage_DeletionNotSaved_KeepsTheImageReadable()
    {
        var performer = await PerformerAsync();
        await SaveAsync(performer, "Face");
        var userId = await DatabaseAsync(db => db.SavedImages.Select(i => i.UserId).SingleAsync());
        await DatabaseAsync(db => db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER refuse BEFORE DELETE ON SavedImages BEGIN SELECT RAISE(ABORT, 'refused'); END"));
        await using var scope = _app.Services.CreateAsyncScope();

        var delete = () => scope.ServiceProvider.GetRequiredService<PerformerAccountService>()
            .DeleteImageAsync(userId, ImageKind.Face, CancellationToken.None);

        await delete.Should().ThrowAsync<DbUpdateException>();
        (await performer.GetAsync("/me/images/Face")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task SavedImage_Unreadable_IsRefusedAndNothingKept()
    {
        var performer = await PerformerAsync();

        var response = await performer.SubmitFilesAsync("/profile/saved", "save-Face", [], ("photo", [1, 2, 3, 4]));

        (await response.Content.ReadAsStringAsync()).Should().Contain("class=\"errors\"");
        StoredFiles().Should().BeEmpty();
    }

    [Fact]
    public async Task SavedImage_IsAddedToAFormOnlyWhenChosenAndAsACopy()
    {
        var (owner, performers) = await ProductionAsync();
        var link = await InviteAsync(owner, performers, "One");
        var performer = await PerformerAsync();
        await SaveAsync(performer, "Face");

        (await HtmlAsync(performer, $"{link}/photos/Face")).Should().Contain("Use my saved photo");
        (await DatabaseAsync(db => db.StagedImages.CountAsync())).Should().Be(0);

        (await ApplyAsync(performer, link, "Face")).EnsureSuccessStatusCode();
        var applied = await DatabaseAsync(db => db.StagedImages.Select(i => new { i.FileId, i.Sha256 }).SingleAsync());
        (await performer.SubmitAsync("/profile/saved", "delete-Face", [])).EnsureSuccessStatusCode();

        (await performer.GetAsync($"{link}/photos/Face/image")).StatusCode.Should().Be(HttpStatusCode.OK);
        StoredFiles().Should().ContainSingle().Which.Should().Contain(applied.FileId.ToString("D"));
    }

    [Fact]
    public async Task Account_PerformingForTwoCompaniesAndOwningOne_JoinsNeitherAsAPerformer()
    {
        var (first, firstPerformers) = await ProductionAsync();
        var (second, secondPerformers) = await ProductionAsync("second@example.com");
        // The performer is also a producer, with a company of their own.
        var performer = await PerformerAsync();
        await performer.CreateCompanyAsync();
        foreach (var (owner, performers) in new[] { (first, firstPerformers), (second, secondPerformers) })
        {
            var link = await InviteAsync(owner, performers, "One");
            await SaveAsync(performer, "IdFront");
            await SaveAsync(performer, "Face");
            await ApplyAsync(performer, link, "IdFront");
            await ApplyAsync(performer, link, "Face");
            await SubmitAsync(performer, link, saveDetails: true);
        }

        var userId = await DatabaseAsync(db => db.Users.Where(u => u.Email == "performer@example.com")
            .Select(u => u.Id).SingleAsync());
        (await DatabaseAsync(db => db.Submissions.CountAsync(s => s.PerformerUserId == userId))).Should().Be(2);
        (await DatabaseAsync(db => db.OrgMembers.CountAsync(m => m.UserId == userId))).Should().Be(1);
        (await DatabaseAsync(db => db.OrgMembers.CountAsync())).Should().Be(3);
        // Performing gives no access to the producer's pages.
        (await performer.GetAsync(firstPerformers)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task SavedImage_OfAnotherPerformer_CannotBeApplied()
    {
        var (owner, performers) = await ProductionAsync();
        var link = await InviteAsync(owner, performers, "One");
        var performer = await PerformerAsync();
        await SaveAsync(performer, "Face");
        var other = await PerformerAsync("other@example.com");

        (await HtmlAsync(other, $"{link}/photos/Face")).Should().NotContain("Use my saved photo");
        (await HtmlAsync(_app.NewBrowser(), $"{link}/photos/Face")).Should().NotContain("Use my saved photo");
    }

    [Fact]
    public async Task Submit_SignedIn_ListsTheRecordForThatPerformerOnlyAndFillsLaterForms()
    {
        var (owner, performers) = await ProductionAsync();
        var first = await InviteAsync(owner, performers, "One");
        var second = await InviteAsync(owner, performers, "Two");
        var performer = await PerformerAsync();
        var other = await PerformerAsync("other@example.com");
        await SaveAsync(performer, "IdFront");
        await SaveAsync(performer, "Face");
        await ApplyAsync(performer, first, "IdFront");
        await ApplyAsync(performer, first, "Face");

        await SubmitAsync(performer, first, saveDetails: true);

        var mine = await HtmlAsync(performer, "/me");
        mine.Should().Contain("Account Title");
        (await HtmlAsync(performer, "/profile/saved")).Should().Contain("Alex").And.Contain("Delete saved details");
        var download = Regex.Match(mine, "href=\"(me/records/[^\"]+/pdf)\"").Groups[1].Value;
        (await performer.GetAsync("/" + download)).Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        (await other.GetAsync("/" + download)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await HtmlAsync(other, "/me")).Should().NotContain("Account Title").And.NotContain("Alex");
        (await DatabaseAsync(db => db.PerformerProfiles.Select(p => p.DetailsProtected).SingleAsync()))
            .Should().NotContain("X1234567");

        (await HtmlAsync(performer, $"{second}/details")).Should().Contain("Fill in my saved details").And.NotContain("X1234567");
        (await HtmlAsync(performer, $"{second}/details?saved=true"))
            .Should().Contain("value=\"X1234567\"").And.Contain("Site, handle, https://example.com/handle");
        (await HtmlAsync(other, $"{second}/details?saved=true")).Should().NotContain("X1234567");

        (await performer.SubmitAsync("/profile/saved", "delete-details", [])).EnsureSuccessStatusCode();
        (await DatabaseAsync(db => db.PerformerProfiles.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task Details_FilledOnRequest_UsesProfileStageNamesAndLinksButNoContacts()
    {
        var (owner, performers) = await ProductionAsync();
        var link = await InviteAsync(owner, performers, "One");
        var performer = await PerformerAsync();
        foreach (var (kind, value) in new[]
                 {
                     ("StageName", "Profile Stage"), ("StageName", "Second Stage"), ("SocialLink", "profile-handle"),
                     ("Email", "profile@example.org"), ("Phone", "+15550100100"),
                 })
        {
            await performer.SubmitAsync("/profile", $"entry-{kind}", new() { ["Value"] = value, ["Platform"] = "Site" });
        }

        (await HtmlAsync(performer, $"{link}/details")).Should().NotContain("Profile Stage");
        var filled = await HtmlAsync(performer, $"{link}/details?saved=true");

        filled.Should().Contain("value=\"Profile Stage\"").And.Contain(">Second Stage</textarea>")
            .And.Contain(">Site, profile-handle</textarea>")
            .And.NotContain("profile@example.org").And.NotContain("15550100100");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Submit_WithoutChoosingToSave_KeepsNoDetails(bool signedIn)
    {
        var (owner, performers) = await ProductionAsync();
        var link = await InviteAsync(owner, performers, "One");
        var performer = signedIn ? await PerformerAsync() : _app.NewBrowser();
        foreach (var kind in new[] { "IdFront", "Face" })
        {
            await performer.SubmitFilesAsync($"{link}/photos/{kind}", "upload", [], ("photo", _photo));
        }

        await SubmitAsync(performer, link, saveDetails: false);

        (await DatabaseAsync(db => db.PerformerProfiles.CountAsync())).Should().Be(0);
        (await DatabaseAsync(db => db.SavedImages.CountAsync())).Should().Be(0);
        (await DatabaseAsync(db => db.Submissions.Select(s => s.PerformerUserId != null).SingleAsync())).Should().Be(signedIn);
    }
}
