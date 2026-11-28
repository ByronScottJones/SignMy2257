using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Security;

namespace SignMy2257.Infrastructure.Productions;

/// <param name="Stored">The stored form, which changes whenever the draft does.</param>
public sealed record SubmissionDraft(PerformerDetails Performer, string Addendum, string Stored);

/// <summary>
/// Details a performer has entered and not yet signed, reachable only through a live invitation and from the
/// browser that entered them. They are encrypted and kept no longer than unsubmitted uploads.
/// </summary>
public sealed class DraftService(
    AppDbContext db, InvitationService invitations, EnvelopeCipher cipher, AuditLog audit, TimeProvider time)
{
    public async Task<SubmissionDraft?> ReadAsync(string token, string? browserKey, CancellationToken cancellationToken)
    {
        if (await invitations.FindOpenAsync(token, cancellationToken).ConfigureAwait(false) is not { } open)
        {
            return null;
        }

        var owner = UploadService.Hash(browserKey);
        var cutoff = time.GetUtcNow().UtcDateTime - UploadService.UnsubmittedLifetime;
        var row = await db.StagedDetails.AsNoTracking()
            .SingleOrDefaultAsync(
                d => d.ParticipationId == open.ParticipationId && d.BrowserHash == owner && d.UpdatedUtc >= cutoff,
                cancellationToken)
            .ConfigureAwait(false);
        return row is null ? null : Open(row);
    }

    /// <summary>Keeps the details, with any addendum this browser had already written. False for a dead link.</summary>
    public Task<bool> SaveAsync(
        string token, string browserKey, PerformerDetails performer, CancellationToken cancellationToken) =>
        WriteAsync(token, browserKey, old => new Content(performer, old?.Addendum ?? ""), cancellationToken);

    /// <summary>Keeps an addendum while the performer goes back to change something.</summary>
    public Task<bool> SaveAddendumAsync(
        string token, string browserKey, string addendum, CancellationToken cancellationToken) =>
        WriteAsync(token, browserKey, old => old is null ? null : old with { Addendum = addendum }, cancellationToken);

    /// <summary>Removes details that were not signed in time and returns how many.</summary>
    public async Task<int> CleanupAsync(CancellationToken cancellationToken)
    {
        var cutoff = time.GetUtcNow().UtcDateTime - UploadService.UnsubmittedLifetime;
        return await db.StagedDetails.Where(d => d.UpdatedUtc < cutoff)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> WriteAsync(
        string token, string browserKey, Func<Content?, Content?> change, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(browserKey);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await invitations.FindOpenAsync(token, cancellationToken).ConfigureAwait(false) is not { } open)
        {
            return false;
        }

        var owner = UploadService.Hash(browserKey);
        var row = await db.StagedDetails
            .SingleOrDefaultAsync(d => d.ParticipationId == open.ParticipationId, cancellationToken)
            .ConfigureAwait(false);
        // Another browser's details are replaced, never carried over.
        var old = row?.BrowserHash == owner ? Open(row) : null;
        if (change(old is null ? null : new Content(old.Performer, old.Addendum)) is not { } content)
        {
            return false;
        }

        if (row is null)
        {
            row = new StagedDetails { ParticipationId = open.ParticipationId, BrowserHash = owner, DataProtected = "" };
            db.StagedDetails.Add(row);
        }

        row.BrowserHash = owner;
        row.DataProtected = cipher.Protect(JsonSerializer.Serialize(content), Context(open.ParticipationId));
        row.UpdatedUtc = time.GetUtcNow().UtcDateTime;
        audit.Add(null, "details.staged", nameof(Participation), open.ParticipationId);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private SubmissionDraft? Open(StagedDetails row) =>
        JsonSerializer.Deserialize<Content>(cipher.Unprotect(row.DataProtected, Context(row.ParticipationId))) is { } c
            ? new SubmissionDraft(c.Performer, c.Addendum, row.DataProtected)
            : null;

    private static string Context(Guid participationId) => $"participation:{participationId:D}:draft";

    private sealed record Content(PerformerDetails Performer, string Addendum);
}
