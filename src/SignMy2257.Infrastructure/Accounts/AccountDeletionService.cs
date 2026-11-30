using Microsoft.EntityFrameworkCore;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Security;
using SignMy2257.Infrastructure.Storage;

namespace SignMy2257.Infrastructure.Accounts;

/// <summary>Permanent deletion of an account (REQ-DATA-8). The caller must have checked the password.</summary>
public sealed class AccountDeletionService(AppDbContext db, EncryptedFileStore files, AuditLog audit)
{
    /// <summary>The companies that would be left without an owner, by name.</summary>
    public async Task<IReadOnlyList<string>> SoleOwnedAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.OrgMembers
            .Where(m => m.UserId == userId && m.Role == OrgRole.Owner
                && !db.OrgMembers.Any(o => o.OrgId == m.OrgId && o.UserId != userId && o.Role == OrgRole.Owner))
            .Join(db.ProducerOrgs, m => m.OrgId, o => o.Id, (m, o) => o.LegalName)
            .OrderBy(name => name)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Removes the account with its profile, saved images, memberships, and sign-in methods. Records the person
    /// submitted stay with their producers, no longer linked to any account.
    /// </summary>
    public async Task<Result> DeleteAsync(Guid userId, CancellationToken cancellationToken)
    {
        List<Guid> doomed;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId, cancellationToken).ConfigureAwait(false);
            if (user is null)
            {
                return Result.NotFound;
            }

            // Checked here so that another owner cannot leave between the check and the deletion.
            var sole = await SoleOwnedAsync(userId, cancellationToken).ConfigureAwait(false);
            if (sole.Count > 0)
            {
                return Result.Invalid("Password",
                    $"You are the only owner of {string.Join(", ", sole)}. Add another owner first.");
            }

            doomed = await db.SavedImages.Where(i => i.UserId == userId).Select(i => i.FileId)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            // Company invitations to this address hold it too.
            db.OrgInvitations.RemoveRange(await db.OrgInvitations
                .Where(i => i.NormalizedEmail == user.NormalizedEmail)
                .ToListAsync(cancellationToken).ConfigureAwait(false));
            db.CoProducerInvitations.RemoveRange(await db.CoProducerInvitations
                .Where(i => i.NormalizedEmail == user.NormalizedEmail)
                .ToListAsync(cancellationToken).ConfigureAwait(false));
            // The database removes what belongs to the account and unlinks the submissions.
            db.Users.Remove(user);
            audit.Add(userId, "account.deleted", nameof(AppUser), userId);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        doomed.ForEach(files.Delete);
        return Result.Ok(userId);
    }
}
