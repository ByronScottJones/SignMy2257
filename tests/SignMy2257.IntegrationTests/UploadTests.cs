using System.Net;
using System.Text.RegularExpressions;
using ImageMagick;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Productions;

namespace SignMy2257.IntegrationTests;

public sealed partial class UploadTests : IDisposable
{
    private readonly TestApp _app = new();
    private readonly byte[] _photo = TestImages.Jpeg(1200, 800);

    public void Dispose() => _app.Dispose();

    private sealed record Setup(Browser Owner, string Page, string Link);

    private async Task<Setup> InviteAsync()
    {
        var owner = _app.NewBrowser();
        await owner.SignUpAsync(_app, "owner@example.com");
        var company = await owner.CreateCompanyAsync();
        var created = await owner.SubmitAsync($"/companies/{company}/productions/new", "production", new()
        {
            ["Input.Title"] = "Upload Title",
            ["Input.OriginalDate"] = DateTime.UtcNow.ToString("yyyy-MM-dd"),
            ["Input.Location"] = "Springfield",
        });
        var page = created.Headers.Location!.OriginalString.Split('?')[0] + "/performers";
        var response = await owner.SubmitAsync(page, "invite-performer", new() { ["Invite.Label"] = "Performer One" });
        var link = Regex.Match(await response.Content.ReadAsStringAsync(), "value=\"https://signmy.example.com(/invite/[^\"]+)\"");
        return new(owner, page, link.Groups[1].Value);
    }

    private static async Task<string> UploadAsync(Browser browser, Setup setup, string kind, byte[] content)
    {
        var response = await browser.SubmitFilesAsync($"{setup.Link}/photos/{kind}", "upload", [], ("photo", content));
        return await response.Content.ReadAsStringAsync();
    }

    [Fact]
    public async Task UploadWithNothingChosen_AsksForAFileWhenThereIsNone()
    {
        var setup = await InviteAsync();

        var html = await UploadAsync(_app.NewBrowser(), setup, "IdFront", []);

        html.Should().Contain("Choose a photo file, then upload it.").And.Contain("Upload chosen file")
            .And.NotContain("upload-saved");
    }

    [Fact]
    public async Task UploadWithNothingChosen_ConfirmsTheEarlierUploadAndOffersToReturn()
    {
        var setup = await InviteAsync();
        var performer = _app.NewBrowser();
        var first = await UploadAsync(performer, setup, "IdFront", _photo);
        first.Should().MatchRegex("id=\"upload-saved\"[^>]*hidden").And.Contain("Upload replacement photo");
        var saved = (await StagedAsync()).Single().Sha256;

        var html = await UploadAsync(performer, setup, "IdFront", []);

        html.Should().Contain("Your earlier upload of this photo was successful")
            .And.Contain("Yes, return to your photos").And.Contain($"href=\"invite/{setup.Link.Split('/')[^1]}\"")
            .And.NotMatchRegex("id=\"upload-saved\"[^>]*hidden").And.NotContain("class=\"errors\"");
        (await StagedAsync()).Single().Sha256.Should().Be(saved);
    }

    private static async Task<string> CheckAsync(Browser browser, Setup setup, Dictionary<string, string> fields)
    {
        var response = await browser.SubmitAsync($"{setup.Link}/details", "performer", fields);
        return await response.Content.ReadAsStringAsync();
    }

    private static async Task<string> EditAsync(Browser browser, Setup setup, Dictionary<string, string> changes)
    {
        var fields = new Dictionary<string, string>
        {
            ["Edit.X0"] = "0",
            ["Edit.Y0"] = "0",
            ["Edit.X1"] = "100",
            ["Edit.Y1"] = "0",
            ["Edit.X2"] = "100",
            ["Edit.Y2"] = "100",
            ["Edit.X3"] = "0",
            ["Edit.Y3"] = "100",
        };
        foreach (var (key, value) in changes)
        {
            fields[key] = value;
        }

        var response = await browser.SubmitAsync($"{setup.Link}/photos/IdFront", "edit", fields);
        return await response.Content.ReadAsStringAsync();
    }

    private static async Task<byte[]> DownloadAsync(Browser browser, Setup setup, string query = "")
    {
        var response = await browser.GetAsync($"{setup.Link}/photos/IdFront/image{query}");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("image/jpeg");
        return await response.Content.ReadAsByteArrayAsync();
    }

    private async Task<List<StagedImage>> StagedAsync()
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().StagedImages.AsNoTracking().ToListAsync();
    }

    private string[] StoredFiles() =>
        Directory.GetFiles(Path.Combine(_app.Volume.DataPath, "files"), "*", SearchOption.AllDirectories);

    [Fact]
    public async Task Upload_Valid_IsStoredEncryptedAndShownToThatBrowser()
    {
        var setup = await InviteAsync();
        var performer = _app.NewBrowser();

        var html = await UploadAsync(performer, setup, "IdFront", _photo);

        html.Should().Contain("Photo uploaded").And.Contain("1200 × 800");
        new MagickImageInfo(await DownloadAsync(performer, setup)).Width.Should().Be(1200);
        StoredFiles().Should().ContainSingle().Which.Should().Match(path => File.ReadAllBytes(path)[0] != 0xff);
    }

    [Fact]
    public async Task Upload_AnotherBrowserWithTheLink_CannotSeeOrChangeTheImage()
    {
        var setup = await InviteAsync();
        await UploadAsync(_app.NewBrowser(), setup, "IdFront", _photo);
        var other = _app.NewBrowser();

        var page = await (await other.GetAsync($"{setup.Link}/photos/IdFront")).Content.ReadAsStringAsync();

        page.Should().Contain("another browser").And.NotContain("/image?");
        (await other.GetAsync($"{setup.Link}/photos/IdFront/image")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CheckAsync(other, setup, InvitationTests.PerformerFields())).Should().Contain("front of your ID.");
        // Even with an upload of its own, the other browser gains nothing of the first image.
        await UploadAsync(other, setup, "Face", _photo);
        (await other.GetAsync($"{setup.Link}/photos/IdFront/image")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Upload_RequiredPhotos_AreAskedFor()
    {
        var setup = await InviteAsync();
        var fields = InvitationTests.PerformerFields();
        fields["Input.IdType"] = "DriverLicense";

        var html = await CheckAsync(_app.NewBrowser(), setup, fields);

        html.Should().Contain("front of your ID.").And.Contain("back of your ID.").And.Contain("your face with");
    }

    [Fact]
    public async Task Upload_Passport_NeedsNoBack()
    {
        var setup = await InviteAsync();
        var performer = _app.NewBrowser();
        await UploadAsync(performer, setup, "IdFront", _photo);
        await UploadAsync(performer, setup, "Face", _photo);

        (await CheckAsync(performer, setup, InvitationTests.PerformerFields()))
            .Should().NotContain("front of your ID.").And.NotContain("back of your ID.");
    }

    [Fact]
    public async Task Upload_Replaced_LeavesOneImage()
    {
        var setup = await InviteAsync();
        var performer = _app.NewBrowser();
        await UploadAsync(performer, setup, "IdFront", _photo);
        await EditAsync(performer, setup, new() { ["Edit.Brightness"] = "10" });

        await UploadAsync(performer, setup, "IdFront", TestImages.Jpeg(1500, 900));

        var after = (await StagedAsync()).Single();
        (after.Width, after.Edit).Should().Be((1500, ""));
        StoredFiles().Should().ContainSingle();
    }

    [Fact]
    public async Task Upload_Refused_ExplainsAndStoresNothing()
    {
        var setup = await InviteAsync();

        var html = await UploadAsync(_app.NewBrowser(), setup, "IdFront", "not an image"u8.ToArray());

        html.Should().Contain("Use a JPEG, PNG, or HEIC image.");
        (await StagedAsync()).Should().BeEmpty();
        StoredFiles().Should().BeEmpty();
    }

    [Fact]
    public async Task Edit_CropAndBrightness_ChangeTheUsedImageAndKeepTheOriginal()
    {
        var setup = await InviteAsync();
        var performer = _app.NewBrowser();
        await UploadAsync(performer, setup, "IdFront", _photo);
        var original = await DownloadAsync(performer, setup);

        var html = await EditAsync(performer, setup,
            new() { ["Edit.X1"] = "75", ["Edit.X2"] = "75", ["Edit.Brightness"] = "-20" });

        html.Should().Contain("Adjustments saved").And.Contain("900 × 800");
        new MagickImageInfo(await DownloadAsync(performer, setup)).Width.Should().Be(900);
        (await DownloadAsync(performer, setup, "?original=true")).Should().Equal(original);
        StoredFiles().Should().HaveCount(2);
    }

    [Fact]
    public async Task Edit_Repeated_StartsFromTheOriginalAndCanBeUndone()
    {
        var setup = await InviteAsync();
        var performer = _app.NewBrowser();
        await UploadAsync(performer, setup, "IdFront", _photo);
        await EditAsync(performer, setup, new() { ["Edit.X1"] = "60", ["Edit.X2"] = "60" });

        // Wider than the first crop, which is possible only from the original.
        (await EditAsync(performer, setup, new() { ["Edit.X1"] = "90", ["Edit.X2"] = "90" })).Should().Contain("1080 × 800");
        var undone = await EditAsync(performer, setup, new() { ["Edit.Reset"] = "true", ["Edit.Contrast"] = "30" });

        undone.Should().Contain("1200 × 800");
        StoredFiles().Should().HaveCount(2);
    }

    [Theory]
    [InlineData("Edit.X1", "40", "too small")]
    [InlineData("Edit.X1", "101", "inside the image")]
    [InlineData("Edit.Brightness", "51", "from -50 to 50")]
    public async Task Edit_Invalid_IsRefusedAndChangesNothing(string field, string value, string message)
    {
        var setup = await InviteAsync();
        var performer = _app.NewBrowser();
        await UploadAsync(performer, setup, "IdFront", _photo);
        var changes = new Dictionary<string, string> { [field] = value };
        if (value == "40")
        {
            changes["Edit.X2"] = value;
            changes["Edit.Y2"] = "60";
            changes["Edit.Y3"] = "60";
        }

        (await EditAsync(performer, setup, changes)).Should().Contain(message);

        (await StagedAsync()).Single().Edit.Should().BeEmpty();
        StoredFiles().Should().ContainSingle();
    }

    [Theory]
    [InlineData("Change.Revoke")]
    [InlineData("Change.Reissue")]
    public async Task Upload_LinkRevokedOrReissued_DeletesTheImages(string action)
    {
        var setup = await InviteAsync();
        await UploadAsync(_app.NewBrowser(), setup, "IdFront", _photo);
        var page = await (await setup.Owner.GetAsync(setup.Page)).Content.ReadAsStringAsync();
        var participation = Regex.Match(page, $"name=\"{action}\" value=\"([^\"]+)\"").Groups[1].Value;

        await setup.Owner.SubmitAsync(setup.Page, "participations", new() { [action] = participation });

        (await StagedAsync()).Should().BeEmpty();
        StoredFiles().Should().BeEmpty();
    }

    [Theory]
    [InlineData(23, 1)]
    [InlineData(25, 0)]
    public async Task Upload_Unsubmitted_IsDeletedAfterADay(int hours, int remaining)
    {
        var setup = await InviteAsync();
        await UploadAsync(_app.NewBrowser(), setup, "IdFront", _photo);
        await using var scope = _app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().StagedImages
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.UploadedUtc, DateTime.UtcNow.AddHours(-hours)));

        await scope.ServiceProvider.GetRequiredService<UploadService>().CleanupAsync(CancellationToken.None);

        (await StagedAsync()).Should().HaveCount(remaining);
        StoredFiles().Should().HaveCount(remaining);
    }

    [Fact]
    public async Task Upload_DeadLink_StoresNothing()
    {
        var setup = await InviteAsync();
        await using var scope = _app.Services.CreateAsyncScope();

        var result = await scope.ServiceProvider.GetRequiredService<UploadService>()
            .SaveAsync("not-a-token", "browser", SignMy2257.Core.ImageKind.IdFront, _photo, CancellationToken.None);

        result.Outcome.Should().Be(SignMy2257.Infrastructure.Companies.Outcome.NotFound);
        StoredFiles().Should().BeEmpty();
        setup.Link.Should().NotBeEmpty();
    }
}
