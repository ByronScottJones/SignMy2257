using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Email;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Security;

namespace SignMy2257.Infrastructure.Productions;

/// <summary>A warning the mail server has not accepted, as an administrator sees it.</summary>
public sealed record UndeliveredWarning(
    Guid ProductionId,
    string ProductionTitle,
    string Company,
    string Recipient,
    DeletionWarningKind Kind,
    DateTime DueUtc,
    int Failures,
    DateTime LastQueuedUtc);

/// <summary>Warns owners before productions expire, then deletes them (REQ-DATA-1 to REQ-DATA-4).</summary>
public sealed class RetentionService(
    AppDbContext db,
    Outbox outbox,
    AuditLog audit,
    DeletionService deletions,
    TimeProvider time,
    IOptions<SignMyOptions> options,
    ILogger<RetentionService> logger)
{
    /// <summary>A warning that could not be delivered is tried again after this long.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromDays(1);

    /// <summary>
    /// Records deliveries, queues due and failed warnings, and deletes productions whose final warning is old
    /// enough. Returns how many productions were deleted. Running it again changes nothing.
    /// </summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        await RecordDeliveriesAsync(cancellationToken).ConfigureAwait(false);
        var horizon = time.GetUtcNow().UtcDateTime.AddDays(-options.Value.RetentionDays) + Retention.FirstWarning;
        var ids = await db.Productions
            .Where(p => p.LastUpdateUtc <= horizon || db.DeletionWarnings.Any(w => w.ProductionId == p.Id))
            .Select(p => p.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var deleted = 0;
        foreach (var id in ids)
        {
            try
            {
                deleted += await ProcessAsync(id, cancellationToken).ConfigureAwait(false) ? 1 : 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DbUpdateException)
            {
                // One production that fails must not hold up the others; the next run tries it again.
                logger.LogError(ex, "Retention of production {ProductionId} failed and will retry", id);
                db.ChangeTracker.Clear();
            }
        }

        return deleted;
    }

    /// <summary>Warnings for a current deletion date that failed and are still not delivered (REQ-DATA-4).</summary>
    public async Task<IReadOnlyList<UndeliveredWarning>> UndeliveredAsync(CancellationToken cancellationToken)
    {
        var rows = await db.DeletionWarnings.AsNoTracking().Where(w => w.AcceptedUtc == null && w.Failures > 0)
            .Join(db.Productions, w => w.ProductionId, p => p.Id, (w, p) => new { Warning = w, p.Title })
            .Join(db.ProductionProducers.Where(p => p.Role == ProducerRole.Primary), x => x.Warning.ProductionId,
                p => p.ProductionId, (x, p) => new { x.Warning, x.Title, p.OrgId })
            .Join(db.ProducerOrgs, x => x.OrgId, o => o.Id, (x, o) => new { x.Warning, x.Title, Company = o.LegalName })
            .Join(db.Users, x => x.Warning.UserId, u => u.Id, (x, u) => new { x.Warning, x.Title, x.Company, u.Email })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.OrderBy(r => r.Warning.DueUtc).ThenBy(r => r.Email, StringComparer.OrdinalIgnoreCase)
            .Select(r => new UndeliveredWarning(
                r.Warning.ProductionId, r.Title, r.Company, r.Email ?? "", r.Warning.Kind, r.Warning.DueUtc,
                r.Warning.Failures, r.Warning.QueuedUtc))
            .ToList();
    }

    private async Task RecordDeliveriesAsync(CancellationToken cancellationToken)
    {
        var pending = await db.DeletionWarnings.Where(w => w.AcceptedUtc == null && w.FailedUtc == null)
            .Join(db.Outbox.Where(m => m.SentUtc != null || m.FailedUtc != null), w => w.MessageId, m => m.Id,
                (w, m) => new { Warning = w, m.SentUtc, m.FailedUtc })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var row in pending)
        {
            row.Warning.AcceptedUtc = row.SentUtc;
            if (row.SentUtc is null)
            {
                row.Warning.FailedUtc = row.FailedUtc;
                row.Warning.Failures++;
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> ProcessAsync(Guid productionId, CancellationToken cancellationToken)
    {
        // The transaction keeps an update from arriving between the check and the deletion.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var production = await db.Productions.AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == productionId, cancellationToken).ConfigureAwait(false);
        if (production is null)
        {
            return false;
        }

        var now = time.GetUtcNow().UtcDateTime;
        var due = Retention.DeletionDueUtc(production.LastUpdateUtc, options.Value.RetentionDays);
        var warnings = await db.DeletionWarnings.Where(w => w.ProductionId == productionId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        // An update, or a changed retention period, cancels the warnings for the earlier date.
        var stale = warnings.Where(w => w.DueUtc != due).ToList();
        var unsent = stale.Select(w => w.MessageId).ToList();
        foreach (var message in await db.Outbox.Where(m => unsent.Contains(m.Id))
            .ToListAsync(cancellationToken).ConfigureAwait(false))
        {
            outbox.Withhold(message);
        }
        db.DeletionWarnings.RemoveRange(stale);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        if (now < due - Retention.FirstWarning)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }

        var owners = await db.ProductionProducers.Where(p => p.ProductionId == productionId)
            .Join(db.OrgMembers.Where(m => m.Role == OrgRole.Owner), p => p.OrgId, m => m.OrgId,
                (p, m) => new { m.UserId, p.Role })
            .Join(db.Users, x => x.UserId, u => u.Id, (x, u) => new { x.UserId, x.Role, u.Email })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var primary = owners.Where(o => o.Role == ProducerRole.Primary).Select(o => o.UserId).ToHashSet();
        var current = warnings.Except(stale).ToList();
        var primaryOrgId = await db.ProductionProducers
            .Where(p => p.ProductionId == productionId && p.Role == ProducerRole.Primary)
            .Select(p => p.OrgId).SingleAsync(cancellationToken).ConfigureAwait(false);

        if (now >= due && current.Any(w => w.Kind == DeletionWarningKind.Final && primary.Contains(w.UserId)
            && w.AcceptedUtc <= now - Retention.FinalWarning))
        {
            audit.Add(null, "production.expired", nameof(Production), productionId);
            var doomed = await deletions.RemoveAsync(null, productionId, null, cancellationToken).ConfigureAwait(false);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            deletions.DeleteFiles(doomed);
            return true;
        }

        // A production already inside the final week gets the final warning only.
        var kind = now >= due - Retention.FinalWarning ? DeletionWarningKind.Final : DeletionWarningKind.First;
        foreach (var owner in owners.DistinctBy(o => o.UserId))
        {
            var warning = current.SingleOrDefault(w => w.UserId == owner.UserId && w.Kind == kind);
            if (warning is not null && !(warning.FailedUtc is not null && warning.QueuedUtc <= now - RetryAfter))
            {
                continue;
            }

            if (warning is null)
            {
                warning = new DeletionWarning
                {
                    Id = Guid.NewGuid(),
                    ProductionId = productionId,
                    UserId = owner.UserId,
                    Kind = kind,
                    DueUtc = due,
                };
                db.DeletionWarnings.Add(warning);
            }

            warning.MessageId = outbox.Add(
                // Every account has an email address.
                "deletion-warning", Message(owner.Email!, production, kind, due, now), primaryOrgId);
            warning.QueuedUtc = now;
            warning.FailedUtc = null;
            audit.Add(null, "deletion-warning.queued", nameof(Production), productionId);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return false;
    }

    // No performer data goes into a message (REQ-MSG-4).
    private EmailMessage Message(
        string to, Production production, DeletionWarningKind kind, DateTime due, DateTime now)
    {
        // Deletion also waits a week after the final warning is delivered.
        var earliest = kind == DeletionWarningKind.Final && now + Retention.FinalWarning > due
            ? now + Retention.FinalWarning
            : due;
        var date = earliest.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var link = $"{options.Value.PublicBaseUrl?.TrimEnd('/')}/productions/{production.Id:D}";
        var prefix = kind == DeletionWarningKind.Final ? "Final warning: " : "";
        return new EmailMessage(
            to,
            $"{prefix}a SignMy2257 production will be deleted on {date}",
            $"The production \"{production.Title}\" and all its records will be deleted on or after {date} (UTC).\n\n"
            + $"Sign in and download its records first:\n{link}\n\n"
            + "Updating the production restarts its retention period. Laws can require you to keep records longer. "
            + "Keeping them is your responsibility.\n\n"
            + "This message goes to company owners and cannot be turned off.");
    }
}
