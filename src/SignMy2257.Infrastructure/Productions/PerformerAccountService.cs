using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Images;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Security;
using SignMy2257.Infrastructure.Storage;

namespace SignMy2257.Infrastructure.Productions;

public sealed record SavedImageInfo(ImageKind Kind, int Width, int Height, string Sha256, DateTime UploadedUtc);

public sealed record SavedDetails(PerformerDetails Details, DateTime UpdatedUtc);

/// <summary>A record the performer submitted while signed in.</summary>
public sealed record OwnRecord(
    Guid SubmissionId, string ProductionTitle, string Producer, DateTime SignedUtc, bool Rejected);

/// <summary>
/// What a performer keeps in their own account (REQ-PERF-4, REQ-PERF-10). Every method is limited to the
/// account it is given, so no performer can reach another's data (REQ-PERF-6).
/// </summary>
public sealed class PerformerAccountService(
    AppDbContext db,
    EnvelopeCipher cipher,
    EncryptedFileStore files,
    AuditLog audit,
    SubmissionService submissions,
    TimeProvider time)
{
    public async Task<IReadOnlyList<SavedImageInfo>> ImagesAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.SavedImages.AsNoTracking().Where(i => i.UserId == userId).OrderBy(i => i.Kind)
            .Select(i => new SavedImageInfo(i.Kind, i.Width, i.Height, i.Sha256, i.UploadedUtc))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<byte[]?> ReadImageAsync(Guid userId, ImageKind kind, CancellationToken cancellationToken)
    {
        var row = await db.SavedImages.AsNoTracking()
            .SingleOrDefaultAsync(i => i.UserId == userId && i.Kind == kind, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        var content = await files.ReadAsync(row.FileId, cancellationToken).ConfigureAwait(false);
        audit.Add(userId, "saved-image.viewed", nameof(SavedImage), row.Id);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return content;
    }

    /// <summary>Processes and keeps one image, replacing an earlier one of the same kind.</summary>
    public async Task<Result> SaveImageAsync(
        Guid userId, ImageKind kind, byte[] upload, CancellationToken cancellationToken)
    {
        var outcome = await ImageProcessor.ProcessAsync(upload, cancellationToken).ConfigureAwait(false);
        if (outcome.Image is not { } image)
        {
            return Result.Invalid(kind.ToString(), outcome.Problem ?? "The image could not be read.");
        }

        var fileId = await files.SaveAsync(image.Jpeg, cancellationToken).ConfigureAwait(false);
        var kept = false;
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var row = await db.SavedImages
                .SingleOrDefaultAsync(i => i.UserId == userId && i.Kind == kind, cancellationToken).ConfigureAwait(false);
            var replaced = row?.FileId;
            if (row is null)
            {
                row = new SavedImage { Id = Guid.NewGuid(), UserId = userId, Kind = kind, Sha256 = "" };
                db.SavedImages.Add(row);
            }

            row.FileId = fileId;
            row.Size = image.Jpeg.Length;
            row.Sha256 = Convert.ToHexString(SHA256.HashData(image.Jpeg));
            row.Width = image.Width;
            row.Height = image.Height;
            row.UploadedUtc = time.GetUtcNow().UtcDateTime;
            audit.Add(userId, "saved-image.uploaded", nameof(SavedImage), row.Id);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            kept = true;
            if (replaced is { } old)
            {
                files.Delete(old);
            }

            return Result.Ok(row.Id);
        }
        finally
        {
            if (!kept)
            {
                files.Delete(fileId);
            }
        }
    }

    public async Task<Result> DeleteImageAsync(Guid userId, ImageKind kind, CancellationToken cancellationToken)
    {
        var row = await db.SavedImages
            .SingleOrDefaultAsync(i => i.UserId == userId && i.Kind == kind, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return Result.NotFound;
        }

        // The file goes first, so a failure never leaves a file that nothing refers to.
        files.Delete(row.FileId);
        db.SavedImages.Remove(row);
        audit.Add(userId, "saved-image.deleted", nameof(SavedImage), row.Id);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok(row.Id);
    }

    public async Task<SavedDetails?> DetailsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var row = await db.PerformerProfiles.AsNoTracking()
            .SingleOrDefaultAsync(p => p.UserId == userId, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        var details = JsonSerializer.Deserialize<PerformerDetails>(
            cipher.Unprotect(row.DetailsProtected, DetailsContext(userId)));
        return details is null ? null : new SavedDetails(details, row.UpdatedUtc);
    }

    public async Task<Result> DeleteDetailsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var row = await db.PerformerProfiles.SingleOrDefaultAsync(p => p.UserId == userId, cancellationToken)
            .ConfigureAwait(false);
        if (row is null)
        {
            return Result.NotFound;
        }

        db.PerformerProfiles.Remove(row);
        audit.Add(userId, "profile.deleted", nameof(PerformerProfile), userId);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok(userId);
    }

    /// <summary>The performer's own records, newest first.</summary>
    public async Task<IReadOnlyList<OwnRecord>> RecordsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var rows = await db.Submissions.AsNoTracking().Where(s => s.PerformerUserId == userId)
            .OrderByDescending(s => s.SignedUtc).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(s =>
        {
            var snapshot = SubmissionService.Snapshot(cipher, s);
            return new OwnRecord(s.Id, snapshot.Production.Title, snapshot.Producers[0].LegalName,
                s.SignedUtc, s.RejectedUtc is not null);
        }).ToList();
    }

    /// <summary>The PDF of one of the performer's own records, otherwise null (REQ-PDF-7).</summary>
    public async Task<RecordFile?> ReadPdfAsync(Guid userId, Guid submissionId, CancellationToken cancellationToken) =>
        await db.Submissions.AnyAsync(s => s.Id == submissionId && s.PerformerUserId == userId, cancellationToken)
            .ConfigureAwait(false)
            ? await submissions.PdfAsync(userId, submissionId, cancellationToken).ConfigureAwait(false)
            : null;

    internal static string DetailsContext(Guid userId) => $"user:{userId:D}:performer";
}
