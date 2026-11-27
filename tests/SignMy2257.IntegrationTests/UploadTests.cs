using System.Text.RegularExpressions;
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

    private async Task<string> SubmitAsync(Setup setup, Dictionary<string, string> fields, params (string, byte[])[] files)
    {
        var response = await _app.NewBrowser().SubmitFilesAsync(setup.Link, "performer", fields, files);
        return await response.Content.ReadAsStringAsync();
    }

    private async Task<List<StagedImage>> StagedAsync()
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().StagedImages.AsNoTracking().ToListAsync();
    }

    private string[] StoredFiles() =>
        Directory.GetFiles(Path.Combine(_app.Volume.DataPath, "files"), "*", SearchOption.AllDirectories);

    [Fact]
    public async Task Upload_Valid_IsStoredEncryptedAndKeptAcrossAttempts()
    {
        var setup = await InviteAsync();
        var incomplete = InvitationTests.PerformerFields();
        incomplete["Input.StageName"] = "";

        var first = await SubmitAsync(setup, incomplete, ("IdFront", _photo), ("Face", _photo));
        var second = await SubmitAsync(setup, InvitationTests.PerformerFields());

        first.Should().Contain("Stage name is required").And.Contain("Received (1200");
        second.Should().Contain("passed the checks");
        (await StagedAsync()).Should().HaveCount(2);
        StoredFiles().Should().HaveCount(2).And.OnlyContain(path => File.ReadAllBytes(path)[0] != 0xff);
    }

    [Fact]
    public async Task Upload_NothingChosen_AsksForEveryRequiredPhoto()
    {
        var setup = await InviteAsync();
        var fields = InvitationTests.PerformerFields();
        fields["Input.IdType"] = "DriverLicense";

        var html = await SubmitAsync(setup, fields);

        html.Should().Contain("front of your ID.").And.Contain("back of your ID.").And.Contain("your face with");
    }

    [Fact]
    public async Task Upload_Passport_NeedsNoBack()
    {
        var setup = await InviteAsync();

        var html = await SubmitAsync(setup, InvitationTests.PerformerFields(), ("IdFront", _photo), ("Face", _photo));

        html.Should().Contain("passed the checks");
    }

    [Fact]
    public async Task Upload_Replaced_LeavesOneFile()
    {
        var setup = await InviteAsync();
        await SubmitAsync(setup, InvitationTests.PerformerFields(), ("IdFront", _photo));
        var before = (await StagedAsync()).Single().FileId;

        await SubmitAsync(setup, InvitationTests.PerformerFields(), ("IdFront", TestImages.Jpeg(1500, 900)));

        var after = (await StagedAsync()).Single();
        after.FileId.Should().NotBe(before);
        after.Width.Should().Be(1500);
        StoredFiles().Should().ContainSingle();
    }

    [Fact]
    public async Task Upload_Refused_NamesTheFileAndStoresNothing()
    {
        var setup = await InviteAsync();

        var html = await SubmitAsync(setup, InvitationTests.PerformerFields(), ("IdFront", "not an image"u8.ToArray()));

        html.Should().Contain("Front of your ID: Use a JPEG, PNG, or HEIC image.").And.NotContain("Add a photo of the front");
        (await StagedAsync()).Should().BeEmpty();
        StoredFiles().Should().BeEmpty();
    }

    [Theory]
    [InlineData("Change.Revoke")]
    [InlineData("Change.Reissue")]
    public async Task Upload_LinkRevokedOrReissued_DeletesTheImages(string action)
    {
        var setup = await InviteAsync();
        await SubmitAsync(setup, InvitationTests.PerformerFields(), ("IdFront", _photo));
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
        await SubmitAsync(setup, InvitationTests.PerformerFields(), ("IdFront", _photo));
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
            .SaveAsync("not-a-token", SignMy2257.Core.ImageKind.IdFront, _photo, CancellationToken.None);

        result.Outcome.Should().Be(SignMy2257.Infrastructure.Companies.Outcome.NotFound);
        StoredFiles().Should().BeEmpty();
        setup.Link.Should().NotBeEmpty();
    }
}
