using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Images;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Storage;

namespace SignMy2257.Infrastructure.Productions;

public sealed record UploadedImage(ImageKind Kind, int Width, int Height);

/// <summary>Images a performer has uploaded but not yet submitted, reachable only through a live invitation.</summary>
public sealed class UploadService(
    AppDbContext db, InvitationService invitations, EncryptedFileStore files, AuditLog audit, TimeProvider time)
{
    public static readonly TimeSpan UnsubmittedLifetime = TimeSpan.FromHours(24);

    public async Task<IReadOnlyList<UploadedImage>?> ListAsync(string token, CancellationToken cancellationToken)
    {
        if (await invitations.FindOpenAsync(token, cancellationToken).ConfigureAwait(false) is not { } open)
        {
            return null;
        }

        return await db.StagedImages.AsNoTracking()
            .Where(i => i.ParticipationId == open.ParticipationId)
            .Select(i => new UploadedImage(i.Kind, i.Width, i.Height))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Processes and stores one image, replacing an earlier one of the same kind.</summary>
    public async Task<Result> SaveAsync(string token, ImageKind kind, byte[] upload, CancellationToken cancellationToken)
    {
        // Nothing is decoded for a link that does not work.
        if (await invitations.FindOpenAsync(token, cancellationToken).ConfigureAwait(false) is null)
        {
            return Result.NotFound;
        }

        var outcome = await ImageProcessor.ProcessAsync(upload, cancellationToken).ConfigureAwait(false);
        if (outcome.Image is not { } image)
        {
            return Result.Invalid(kind.ToString(), outcome.Problem!);
        }

        var fileId = await files.SaveAsync(image.Jpeg, cancellationToken).ConfigureAwait(false);
        var kept = false;
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            // The link may have been revoked while the image was processed.
            if (await invitations.FindOpenAsync(token, cancellationToken).ConfigureAwait(false) is not { } open)
            {
                return Result.NotFound;
            }

            var row = await db.StagedImages
                .SingleOrDefaultAsync(i => i.ParticipationId == open.ParticipationId && i.Kind == kind, cancellationToken)
                .ConfigureAwait(false);
            var replaced = row?.FileId;
            if (row is null)
            {
                row = new StagedImage { Id = Guid.NewGuid(), ParticipationId = open.ParticipationId, Kind = kind, Sha256 = "" };
                db.StagedImages.Add(row);
            }

            row.FileId = fileId;
            row.Size = image.Jpeg.Length;
            row.Sha256 = Convert.ToHexString(SHA256.HashData(image.Jpeg));
            row.Width = image.Width;
            row.Height = image.Height;
            row.UploadedUtc = time.GetUtcNow().UtcDateTime;
            audit.Add(null, "image.uploaded", nameof(Participation), open.ParticipationId);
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

    /// <summary>Removes uploads that were not submitted in time and returns how many.</summary>
    public async Task<int> CleanupAsync(CancellationToken cancellationToken)
    {
        var cutoff = time.GetUtcNow().UtcDateTime - UnsubmittedLifetime;
        var expired = await db.StagedImages.Where(i => i.UploadedUtc < cutoff)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        // Files go first: an interrupted run leaves rows that the next run finishes.
        foreach (var image in expired)
        {
            files.Delete(image.FileId);
        }

        db.StagedImages.RemoveRange(expired);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return expired.Count;
    }
}
