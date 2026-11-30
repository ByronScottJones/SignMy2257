using Microsoft.EntityFrameworkCore;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Persistence;

namespace SignMy2257.Infrastructure.Email;

/// <summary>A refused email as an administrator sees it. The recipient is named only if they have an account.</summary>
public sealed record RefusedEmail(DateTime Utc, string Company, string Member, string? Recipient);

/// <summary>
/// How many performer invitations and reminders an address accepts in 24 hours (REQ-MSG-6), and the refusals
/// that limit caused.
/// </summary>
public sealed class EmailLimitService(AppDbContext db, AuditLog audit, TimeProvider time)
{
    public const int MaxListed = 100;

    public async Task<int> GetAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.Users.Where(u => u.Id == userId).Select(u => u.PerformerEmailsPerDay)
            .SingleAsync(cancellationToken).ConfigureAwait(false) ?? MessagePolicy.DefaultRecipientLimit;

    /// <summary>Saves the account holder's own limit.</summary>
    public async Task<Result> SetAsync(Guid userId, string? value, CancellationToken cancellationToken)
    {
        if (!MessagePolicy.TryParseRecipientLimit(value, out var limit))
        {
            return Result.Invalid("Limit", $"Enter a whole number from 0 to {MessagePolicy.MaxRecipientLimit}.");
        }

        var user = await db.Users.SingleAsync(u => u.Id == userId, cancellationToken).ConfigureAwait(false);
        if (user.PerformerEmailsPerDay != limit)
        {
            user.PerformerEmailsPerDay = limit;
            audit.Add(userId, "account.email-limit-changed", nameof(AppUser), userId);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return Result.Ok(userId);
    }

    /// <summary>
    /// The limit for an address, and the account it belongs to. Only a confirmed address counts, so nobody can
    /// set the limit for an address that is not theirs.
    /// </summary>
    internal async Task<(Guid? UserId, int Limit)> ForAddressAsync(string address, CancellationToken cancellationToken)
    {
        var normalized = address.Normalize().ToUpperInvariant();
        var user = await db.Users.Where(u => u.NormalizedEmail == normalized && u.EmailConfirmed)
            .Select(u => new { u.Id, u.PerformerEmailsPerDay })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return (user?.Id, user?.PerformerEmailsPerDay ?? MessagePolicy.DefaultRecipientLimit);
    }

    /// <summary>Records a refusal in the caller's unit of work.</summary>
    internal void Refused(Guid orgId, Guid memberUserId, Guid? recipientUserId) =>
        db.EmailRefusals.Add(new EmailRefusal
        {
            Id = Guid.NewGuid(),
            Utc = time.GetUtcNow().UtcDateTime,
            OrgId = orgId,
            MemberUserId = memberUserId,
            RecipientUserId = recipientUserId,
        });

    public Task<int> RefusalCountAsync(CancellationToken cancellationToken)
    {
        var since = time.GetUtcNow().UtcDateTime - MessagePolicy.RefusalKept;
        return db.EmailRefusals.CountAsync(r => r.Utc > since, cancellationToken);
    }

    /// <summary>The newest refusals, for an administrator.</summary>
    public async Task<IReadOnlyList<RefusedEmail>> RefusalsAsync(CancellationToken cancellationToken)
    {
        var since = time.GetUtcNow().UtcDateTime - MessagePolicy.RefusalKept;
        var rows = await db.EmailRefusals.AsNoTracking().Where(r => r.Utc > since)
            .OrderByDescending(r => r.Utc).Take(MaxListed)
            .Select(r => new
            {
                r.Utc,
                Company = db.ProducerOrgs.Where(o => o.Id == r.OrgId).Select(o => o.LegalName).FirstOrDefault(),
                Member = db.Users.Where(u => u.Id == r.MemberUserId).Select(u => u.Email).FirstOrDefault(),
                Recipient = db.Users.Where(u => u.Id == r.RecipientUserId).Select(u => u.Email).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(r => new RefusedEmail(
            r.Utc, r.Company ?? "a removed company", r.Member ?? "a former member", r.Recipient)).ToList();
    }
}
