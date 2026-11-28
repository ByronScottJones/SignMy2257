using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Security;

namespace SignMy2257.Infrastructure.Accounts;

public sealed record ProfileItem(Guid Id, ContactKind Kind, ContactValue Value);

/// <summary>An account's own contact entries. Every method is limited to the account it is given.</summary>
public sealed class ProfileService(AppDbContext db, EnvelopeCipher cipher, AuditLog audit, TimeProvider time)
{
    /// <summary>The account's entries, oldest first within each kind.</summary>
    public async Task<IReadOnlyList<ProfileItem>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        var rows = await db.ProfileEntries.AsNoTracking().Where(e => e.UserId == userId)
            .OrderBy(e => e.Kind).ThenBy(e => e.CreatedUtc).ThenBy(e => e.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(e => new ProfileItem(e.Id, e.Kind, Read(e))).ToList();
    }

    public Task<Result> AddAsync(
        Guid userId, ContactKind kind, ContactValue value, CancellationToken cancellationToken) =>
        SaveAsync(userId, null, kind, value, cancellationToken);

    public async Task<Result> UpdateAsync(
        Guid userId, Guid entryId, ContactValue value, CancellationToken cancellationToken)
    {
        var kind = await db.ProfileEntries.Where(e => e.Id == entryId && e.UserId == userId)
            .Select(e => (ContactKind?)e.Kind).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return kind is { } found
            ? await SaveAsync(userId, entryId, found, value, cancellationToken).ConfigureAwait(false)
            : Result.NotFound;
    }

    public async Task<Result> DeleteAsync(Guid userId, Guid entryId, CancellationToken cancellationToken)
    {
        var row = await db.ProfileEntries.SingleOrDefaultAsync(e => e.Id == entryId && e.UserId == userId, cancellationToken)
            .ConfigureAwait(false);
        if (row is null)
        {
            return Result.NotFound;
        }

        db.ProfileEntries.Remove(row);
        audit.Add(userId, "profile-entry.deleted", nameof(ProfileEntry), entryId);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok(entryId);
    }

    private async Task<Result> SaveAsync(
        Guid userId, Guid? entryId, ContactKind kind, ContactValue value, CancellationToken cancellationToken)
    {
        var entry = ContactRules.Normalize(kind, value);
        var errors = ContactRules.Validate(kind, entry);
        if (errors.Count > 0)
        {
            return Result.Invalid(errors);
        }

        // The checks against the other entries and the write happen together.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await db.ProfileEntries.Where(e => e.UserId == userId && e.Kind == kind)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (rows.Any(e => e.Id != entryId && ContactRules.IsSame(Read(e), entry)))
        {
            return Result.Invalid(nameof(ContactValue.Value), "That entry is already in your profile.");
        }

        var row = rows.SingleOrDefault(e => e.Id == entryId);
        var added = entryId is null;
        if (added)
        {
            if (rows.Count >= ContactRules.MaxPerKind)
            {
                return Result.Invalid(nameof(ContactValue.Value),
                    $"You can keep at most {ContactRules.MaxPerKind} entries of each kind.");
            }

            row = new ProfileEntry
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Kind = kind,
                ValueProtected = "",
                CreatedUtc = time.GetUtcNow().UtcDateTime,
            };
            db.ProfileEntries.Add(row);
        }

        if (row is null)
        {
            return Result.NotFound;
        }

        row.ValueProtected = cipher.Protect(JsonSerializer.Serialize(entry), Context(row.Id));
        audit.Add(userId, added ? "profile-entry.added" : "profile-entry.changed", nameof(ProfileEntry), row.Id);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok(row.Id);
    }

    private ContactValue Read(ProfileEntry row) =>
        JsonSerializer.Deserialize<ContactValue>(cipher.Unprotect(row.ValueProtected, Context(row.Id)))
        ?? new ContactValue("");

    private static string Context(Guid id) => $"profile-entry:{id:D}";
}
