using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Email;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Productions;

namespace SignMy2257.IntegrationTests;

/// <summary>Deletion warnings and automatic deletion, on a controlled clock.</summary>
public sealed partial class SubmissionTests
{
    private const string Owner = "owner@example.com";

    // The example in ENGINEERING.md: due 365 days later, on 2028-02-29.
    private static readonly DateTime Updated = new(2027, 3, 1, 10, 0, 0, DateTimeKind.Utc);

    private static DateTimeOffset At(int year, int month, int day, int hour = 10) =>
        new(year, month, day, hour, 0, 0, TimeSpan.Zero);

    private async Task<Setup> ExpiringAsync()
    {
        var setup = await SubmittedAsync();
        await DatabaseAsync(db => db.Productions.ExecuteUpdateAsync(s => s.SetProperty(p => p.LastUpdateUtc, Updated)));
        return setup;
    }

    /// <summary>The daily task, then delivery of what it queued. Returns how many productions it deleted.</summary>
    private async Task<int> DailyAsync(DateTimeOffset now)
    {
        _app.Clock.Now = now;
        var deleted = await ServiceAsync<RetentionService, int>(r => r.RunAsync(CancellationToken.None));
        await DeliverAsync(now);
        return deleted;
    }

    /// <summary>Sends queued mail, allowing every retry the outbox makes.</summary>
    private async Task DeliverAsync(DateTimeOffset now)
    {
        for (var attempt = 0; attempt <= OutboxProcessor.MaxRetries; attempt++)
        {
            _app.Clock.Now = now.AddHours(attempt);
            await ServiceAsync<OutboxProcessor, bool>(async outbox =>
            {
                await outbox.ProcessDueAsync(CancellationToken.None);
                return true;
            });
        }

        _app.Clock.Now = now;
    }

    private List<EmailMessage> Warnings(string to = Owner) =>
        _app.Email.Sent.Where(m => m.To == to && m.Subject.Contains("will be deleted")).ToList();

    private Task<int> ProductionsAsync() => DatabaseAsync(db => db.Productions.CountAsync());

    private async Task AddMemberAsync(string email, OrgRole role)
    {
        await _app.NewBrowser().SignUpAsync(_app, email);
        await DatabaseAsync(async db =>
        {
            db.OrgMembers.Add(new OrgMember
            {
                OrgId = await db.ProducerOrgs.Select(o => o.Id).SingleAsync(),
                UserId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync(),
                Role = role,
            });
            return await db.SaveChangesAsync();
        });
    }

    [Fact]
    public async Task Retention_Example_WarnsTwiceAndDeletesAWeekAfterTheLateFinalWarning()
    {
        var setup = await ExpiringAsync();

        await DailyAsync(At(2028, 1, 30, 9));
        Warnings().Should().BeEmpty();
        await DailyAsync(At(2028, 1, 30));
        await DailyAsync(At(2028, 1, 31));
        var first = Warnings().Should().ContainSingle().Subject;
        first.Subject.Should().Contain("2028-02-29").And.NotStartWith("Final");
        first.Body.Should().Contain("Signed Title").And.Contain($"{TestApp.BaseUrl}/productions/{setup.Production}")
            .And.NotContain("Performer One").And.NotContain("Quinn");

        // The mail server first accepts the final warning on 2028-02-27.
        _app.Email.Fail = true;
        await DailyAsync(At(2028, 2, 22));
        await DailyAsync(At(2028, 2, 23, 11));
        _app.Email.Fail = false;
        await DailyAsync(At(2028, 2, 27));
        Warnings().Should().HaveCount(2);
        Warnings()[1].Subject.Should().StartWith("Final warning").And.Contain("2028-03-05");

        (await DailyAsync(At(2028, 2, 29, 12))).Should().Be(0);
        (await DailyAsync(At(2028, 3, 5, 9))).Should().Be(0);
        (await ProductionsAsync()).Should().Be(1);
        (await DailyAsync(At(2028, 3, 5, 11))).Should().Be(1);

        (await RowsAsync()).Should().OnlyContain(count => count == 0);
        StoredFiles().Should().BeEmpty();
        (await DatabaseAsync(db => db.DeletionWarnings.CountAsync())).Should().Be(0);
        (await DatabaseAsync(db => db.AuditEvents.Where(e => e.Action == "production.expired").CountAsync())).Should().Be(1);
        Warnings().Should().HaveCount(2);
    }

    [Fact]
    public async Task Retention_WarningsOnTime_DeletesOnlyOnceDue()
    {
        await ExpiringAsync();
        await DailyAsync(At(2028, 2, 22));

        (await DailyAsync(At(2028, 2, 29, 9))).Should().Be(0);
        (await DailyAsync(At(2028, 2, 29, 11))).Should().Be(1);
    }

    [Fact]
    public async Task Retention_UndeliveredFinalWarning_IsRetriedDailyAndHoldsDeletion()
    {
        await ExpiringAsync();
        _app.Email.Fail = true;

        await DailyAsync(At(2028, 2, 22));
        await DailyAsync(At(2028, 2, 22, 20));
        (await DatabaseAsync(db => db.Outbox.CountAsync(m => m.Kind == "deletion-warning"))).Should().Be(1);
        await DailyAsync(At(2028, 2, 23, 11));
        await DailyAsync(At(2028, 3, 24));
        (await DailyAsync(At(2028, 4, 24))).Should().Be(0);

        (await ProductionsAsync()).Should().Be(1);
        (await DatabaseAsync(db => db.Outbox.CountAsync(m => m.Kind == "deletion-warning"))).Should().Be(4);
        var warnings = await ServiceAsync<RetentionService, IReadOnlyList<UndeliveredWarning>>(
            r => r.UndeliveredAsync(CancellationToken.None));
        warnings.Should().ContainSingle().Which.Should().Match<UndeliveredWarning>(w =>
            w.Recipient == Owner && w.Kind == DeletionWarningKind.Final && w.Failures >= 3);
    }

    [Fact]
    public async Task Retention_OneOwnerUnreachable_DeletesAndMembersGetNothing()
    {
        await ExpiringAsync();
        await AddMemberAsync("second@example.com", OrgRole.Owner);
        await AddMemberAsync("member@example.com", OrgRole.Member);
        _app.Email.FailTo = Owner;

        await DailyAsync(At(2028, 2, 22));

        Warnings("second@example.com").Should().ContainSingle();
        Warnings("member@example.com").Should().BeEmpty();
        (await DailyAsync(At(2028, 3, 1))).Should().Be(1);
    }

    [Fact]
    public async Task Retention_Update_CancelsEarlierWarnings()
    {
        var setup = await ExpiringAsync();
        await DailyAsync(At(2028, 2, 22));
        var later = Updated.AddMonths(11);
        await DatabaseAsync(db => db.Productions.ExecuteUpdateAsync(s => s.SetProperty(p => p.LastUpdateUtc, later)));

        (await DailyAsync(At(2028, 3, 10))).Should().Be(0);

        (await DatabaseAsync(db => db.DeletionWarnings.CountAsync())).Should().Be(0);
        // The next period starts its own warnings, and the old final warning does not count for it.
        (await DailyAsync(At(2029, 2, 10))).Should().Be(0);
        Warnings().Should().HaveCount(2);
        (await ProductionsAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Retention_AlreadyOverdue_StillGivesAFinalWarningAndAWeek()
    {
        await ExpiringAsync();

        (await DailyAsync(At(2029, 6, 1))).Should().Be(0);

        Warnings().Should().ContainSingle().Which.Subject.Should().StartWith("Final warning").And.Contain("2029-06-08");
        (await DailyAsync(At(2029, 6, 8, 9))).Should().Be(0);
        (await DailyAsync(At(2029, 6, 8, 11))).Should().Be(1);
    }

    [Fact]
    public async Task Retention_RecentProduction_DoesNothing()
    {
        await SubmittedAsync();

        (await DailyAsync(DateTimeOffset.UtcNow)).Should().Be(0);

        Warnings().Should().BeEmpty();
        (await ProductionsAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Retention_ManualDeletion_DropsWarningsNotYetSent()
    {
        var setup = await ExpiringAsync();
        _app.Clock.Now = At(2028, 2, 22);
        await ServiceAsync<RetentionService, int>(r => r.RunAsync(CancellationToken.None));
        _app.Clock.Now = null;
        await ArchiveAsync(setup);

        await ConfirmAsync(setup.Owner, ProductionDeletion(setup));
        await DeliverAsync(DateTimeOffset.UtcNow);

        Warnings().Should().BeEmpty();
        (await ProductionsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Admin_Warnings_AreForAdministratorsOnly()
    {
        var setup = await SubmittedAsync();

        (await setup.Owner.GetAsync("/admin/warnings")).Headers.Location!.OriginalString.Should().Contain("/account/denied");
    }
}
