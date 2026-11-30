using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Images;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Storage;

namespace SignMy2257.Infrastructure.Productions;

/// <summary>An uploaded image. Only the browser that uploaded it may see or change it.</summary>
public sealed record UploadedImage(ImageKind Kind, bool Mine, int Width, int Height, string Sha256, ImageEdit Edit);

/// <summary>Images a performer has uploaded but not yet submitted, reachable only through a live invitation.</summary>
public sealed class UploadService(
    AppDbContext db, InvitationService invitations, EncryptedFileStore files, AuditLog audit, TimeProvider time)
{
    public static readonly TimeSpan UnsubmittedLifetime = TimeSpan.FromHours(24);

    public async Task<IReadOnlyList<UploadedImage>?> ListAsync(
        string token, string? browserKey, CancellationToken cancellationToken)
    {
        if (await invitations.FindOpenAsync(token, cancellationToken).ConfigureAwait(false) is not { } open)
        {
            return null;
        }

        var rows = await db.StagedImages.AsNoTracking()
            .Where(i => i.ParticipationId == open.ParticipationId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var owner = Hash(browserKey);
        return rows.Select(i => i.BrowserHash == owner
            ? new UploadedImage(i.Kind, true, i.Width, i.Height, i.Sha256, Read(i.Edit))
            : new UploadedImage(i.Kind, false, 0, 0, "", new ImageEdit())).ToList();
    }

    /// <summary>The adjusted image, or the one it was made from; null unless this browser uploaded it.</summary>
    public async Task<byte[]?> ReadAsync(
        string token, string? browserKey, ImageKind kind, bool original, CancellationToken cancellationToken)
    {
        if (await FindMineAsync(token, browserKey, kind, cancellationToken).ConfigureAwait(false) is not { } row)
        {
            return null;
        }

        var content = await files.ReadAsync(original ? row.SourceFileId : row.FileId, cancellationToken).ConfigureAwait(false);
        audit.Add(null, "image.viewed", nameof(Participation), row.ParticipationId);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return content;
    }

    /// <summary>Processes and stores one image, replacing an earlier one of the same kind.</summary>
    public async Task<Result> SaveAsync(
        string token, string browserKey, ImageKind kind, byte[] upload, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(browserKey);
        // Nothing is decoded for a link that does not work.
        if (await invitations.FindOpenAsync(token, cancellationToken).ConfigureAwait(false) is null)
        {
            return Result.NotFound;
        }

        var outcome = await ImageProcessor.ProcessAsync(upload, cancellationToken).ConfigureAwait(false);
        if (outcome.Image is not { } image)
        {
            // There is a problem whenever there is no image.
            return Result.Invalid(kind.ToString(), outcome.Problem!);
        }

        return await StageAsync(token, browserKey, kind, image, "image.uploaded", cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Copies one of the performer's saved images into this form, because they chose to (REQ-PERF-11). The
    /// form keeps its own copy, so later changes to the saved image do not affect it.
    /// </summary>
    public async Task<Result> ApplySavedAsync(
        Guid userId, string token, string browserKey, ImageKind kind, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(browserKey);
        var saved = await db.SavedImages.AsNoTracking()
            .SingleOrDefaultAsync(i => i.UserId == userId && i.Kind == kind, cancellationToken).ConfigureAwait(false);
        if (saved is null || await invitations.FindOpenAsync(token, cancellationToken).ConfigureAwait(false) is null)
        {
            return Result.NotFound;
        }

        var content = await files.ReadAsync(saved.FileId, cancellationToken).ConfigureAwait(false);
        return await StageAsync(token, browserKey, kind, new ProcessedImage(content, saved.Width, saved.Height),
            "image.applied", cancellationToken).ConfigureAwait(false);
    }

    private async Task<Result> StageAsync(
        string token, string browserKey, ImageKind kind, ProcessedImage image, string action,
        CancellationToken cancellationToken)
    {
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
            Guid[] replaced = row is null ? [] : [row.FileId, row.SourceFileId];
            if (row is null)
            {
                row = new StagedImage
                {
                    Id = Guid.NewGuid(),
                    ParticipationId = open.ParticipationId,
                    Kind = kind,
                    Sha256 = "",
                    BrowserHash = "",
                };
                db.StagedImages.Add(row);
            }

            row.SourceFileId = fileId;
            row.Edit = "";
            row.BrowserHash = Hash(browserKey);
            Describe(row, fileId, image);
            row.UploadedUtc = time.GetUtcNow().UtcDateTime;
            audit.Add(null, action, nameof(Participation), open.ParticipationId);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            kept = true;
            foreach (var old in replaced)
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

    /// <summary>Redoes the adjustments from the processed upload, so repeated edits do not accumulate.</summary>
    public async Task<Result> EditAsync(
        string token, string? browserKey, ImageKind kind, ImageEdit edit, CancellationToken cancellationToken)
    {
        if (await FindMineAsync(token, browserKey, kind, cancellationToken).ConfigureAwait(false) is not { } found)
        {
            return Result.NotFound;
        }

        var errors = edit.Validate();
        if (errors.Count > 0)
        {
            return Result.Invalid(errors);
        }

        var source = await files.ReadAsync(found.SourceFileId, cancellationToken).ConfigureAwait(false);
        var outcome = await ImageProcessor.EditAsync(source, edit, cancellationToken).ConfigureAwait(false);
        if (outcome.Image is not { } image)
        {
            // There is a problem whenever there is no image.
            return Result.Invalid(nameof(ImageEdit.Corners), outcome.Problem!);
        }

        var fileId = await files.SaveAsync(image.Jpeg, cancellationToken).ConfigureAwait(false);
        var kept = false;
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            // The image may have been replaced or the link revoked meanwhile.
            if (await FindMineAsync(token, browserKey, kind, cancellationToken).ConfigureAwait(false) is not { } row
                || row.SourceFileId != found.SourceFileId)
            {
                return Result.NotFound;
            }

            var replaced = row.FileId;
            row.Edit = JsonSerializer.Serialize(edit);
            Describe(row, fileId, image);
            db.StagedImages.Update(row);
            audit.Add(null, "image.edited", nameof(Participation), row.ParticipationId);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            kept = true;
            if (replaced != row.SourceFileId)
            {
                files.Delete(replaced);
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
        db.StagedImages.RemoveRange(expired);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        foreach (var image in expired)
        {
            files.Delete(image.FileId);
            files.Delete(image.SourceFileId);
        }

        return expired.Count;
    }

    private async Task<StagedImage?> FindMineAsync(
        string token, string? browserKey, ImageKind kind, CancellationToken cancellationToken)
    {
        if (await invitations.FindOpenAsync(token, cancellationToken).ConfigureAwait(false) is not { } open)
        {
            return null;
        }

        var owner = Hash(browserKey);
        return await db.StagedImages.AsNoTracking()
            .SingleOrDefaultAsync(
                i => i.ParticipationId == open.ParticipationId && i.Kind == kind && i.BrowserHash == owner,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static void Describe(StagedImage row, Guid fileId, ProcessedImage image)
    {
        row.FileId = fileId;
        row.Size = image.Jpeg.Length;
        row.Sha256 = Convert.ToHexString(SHA256.HashData(image.Jpeg));
        row.Width = image.Width;
        row.Height = image.Height;
    }

    private static ImageEdit Read(string json) =>
        json.Length == 0 ? new ImageEdit() : JsonSerializer.Deserialize<ImageEdit>(json) ?? new ImageEdit();

    // A missing key hashes to a value no stored row has, because keys are never empty.
    internal static string Hash(string? key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key ?? string.Empty)));
}
