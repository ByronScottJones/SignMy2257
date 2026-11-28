using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Accounts;
using SignMy2257.Infrastructure.Persistence;

namespace SignMy2257.IntegrationTests;

/// <summary>Deleting an account.</summary>
public sealed partial class PerformerAccountTests
{
    private static Task<HttpResponseMessage> DeleteAccountAsync(Browser browser, string password = Browser.Password) =>
        browser.SubmitAsync("/profile/security", "delete-account", new() { ["Delete.DeletePassword"] = password });

    private Task<Guid> UserAsync(string email) =>
        DatabaseAsync(db => db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync());

    private Task<int> AddMemberAsync(Guid userId, OrgRole role) => DatabaseAsync(async db =>
    {
        db.OrgMembers.Add(new OrgMember
        {
            OrgId = await db.ProducerOrgs.Select(o => o.Id).SingleAsync(),
            UserId = userId,
            Role = role,
        });
        return await db.SaveChangesAsync();
    });

    [Fact]
    public async Task DeleteAccount_Performer_RemovesWhatIsTheirsAndKeepsTheProducersRecord()
    {
        var (owner, performers) = await ProductionAsync();
        var link = await InviteAsync(owner, performers, "One");
        var performer = await PerformerAsync();
        var userId = await UserAsync("performer@example.com");
        await SaveAsync(performer, "IdFront");
        await SaveAsync(performer, "Face");
        await ApplyAsync(performer, link, "IdFront");
        await ApplyAsync(performer, link, "Face");
        await SubmitAsync(performer, link, saveDetails: true);
        await AddMemberAsync(userId, OrgRole.Member);
        await DatabaseAsync(async db =>
        {
            db.ProfileEntries.Add(new ProfileEntry { Id = Guid.NewGuid(), UserId = userId, Kind = ContactKind.Phone, ValueProtected = "x" });
            return await db.SaveChangesAsync();
        });
        var files = StoredFiles().Length;
        var saved = await DatabaseAsync(db => db.SavedImages.CountAsync());

        var page = await HtmlAsync(performer, "/profile/security");
        var response = await DeleteAccountAsync(performer);

        page.Should().Contain("cannot").And.Contain("Delete my account permanently").And.NotContain("only owner of");
        response.StatusCode.Should().Be(HttpStatusCode.Found);
        response.Headers.Location!.OriginalString.Should().Contain("account/deleted");
        (await DatabaseAsync(async db => new[]
        {
            await db.Users.CountAsync(u => u.Id == userId), await db.SavedImages.CountAsync(),
            await db.PerformerProfiles.CountAsync(), await db.ProfileEntries.CountAsync(),
            await db.OrgMembers.CountAsync(m => m.UserId == userId),
        })).Should().OnlyContain(count => count == 0);
        StoredFiles().Should().HaveCount(files - saved);
        var submission = await DatabaseAsync(db => db.Submissions.AsNoTracking().SingleAsync());
        submission.PerformerUserId.Should().BeNull();
        (await owner.GetAsync($"{performers}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await DatabaseAsync(db => db.GeneratedPdfs.CountAsync())).Should().Be(1);
        (await performer.GetAsync("/me")).StatusCode.Should().Be(HttpStatusCode.Found);
        (await performer.LoginAsync("performer@example.com")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _app.LatestEmailAsync("performer@example.com")).Subject.Should().Contain("was deleted");
        (await DatabaseAsync(db => db.AuditEvents.CountAsync(e => e.Action == "account.deleted" && e.TargetId == userId)))
            .Should().Be(1);
    }

    [Fact]
    public async Task DeleteAccount_WrongPassword_DeletesNothingAndLocksAfterFiveTries()
    {
        var performer = await PerformerAsync();

        var first = await (await DeleteAccountAsync(performer, "not the password at all")).Content.ReadAsStringAsync();
        for (var attempt = 2; attempt <= 5; attempt++)
        {
            await DeleteAccountAsync(performer, "not the password at all");
        }

        var locked = await (await DeleteAccountAsync(performer)).Content.ReadAsStringAsync();

        first.Should().Contain("Nothing was deleted");
        locked.Should().Contain("Too many wrong passwords");
        (await DatabaseAsync(db => db.Users.CountAsync())).Should().Be(1);
    }

    [Fact]
    public async Task DeleteAccount_OnlyOwner_IsRefusedUntilAnotherOwnerExists()
    {
        var (owner, _) = await ProductionAsync();

        var page = await HtmlAsync(owner, "/profile/security");
        var refused = await (await DeleteAccountAsync(owner)).Content.ReadAsStringAsync();

        page.Should().Contain("only owner of").And.Contain("Example Studios");
        refused.Should().Contain("Add another owner first");
        (await DatabaseAsync(db => db.Users.CountAsync())).Should().Be(1);

        await PerformerAsync("second@example.com");
        await AddMemberAsync(await UserAsync("second@example.com"), OrgRole.Owner);
        (await DeleteAccountAsync(owner)).StatusCode.Should().Be(HttpStatusCode.Found);

        (await DatabaseAsync(db => db.Users.CountAsync())).Should().Be(1);
        (await DatabaseAsync(db => db.ProducerOrgs.CountAsync())).Should().Be(1);
        (await DatabaseAsync(db => db.Productions.CountAsync())).Should().Be(1);
    }

    [Fact]
    public async Task DeleteAccount_DatabaseSaveFails_KeepsTheSavedImages()
    {
        var performer = await PerformerAsync();
        await SaveAsync(performer, "Face");
        var userId = await UserAsync("performer@example.com");
        await DatabaseAsync(db => db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER refuse BEFORE DELETE ON AspNetUsers BEGIN SELECT RAISE(ABORT, 'refused'); END"));
        await using var scope = _app.Services.CreateAsyncScope();

        var delete = () => scope.ServiceProvider.GetRequiredService<AccountDeletionService>()
            .DeleteAsync(userId, CancellationToken.None);

        await delete.Should().ThrowAsync<DbUpdateException>();
        StoredFiles().Should().ContainSingle();
    }
}
