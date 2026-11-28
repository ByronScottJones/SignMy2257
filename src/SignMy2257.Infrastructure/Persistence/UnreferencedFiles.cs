using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SignMy2257.Infrastructure.Storage;

namespace SignMy2257.Infrastructure.Persistence;

/// <summary>
/// Removes stored files that no database row refers to, such as those left when the process stopped between
/// writing or deleting a file and saving the database (ENGINEERING.md section 6).
/// </summary>
public sealed class UnreferencedFiles(
    AppDbContext db, EncryptedFileStore files, TimeProvider time, ILogger<UnreferencedFiles> logger)
{
    /// <summary>A newer file may belong to a change that is still being saved.</summary>
    public static readonly TimeSpan MinimumAge = TimeSpan.FromDays(1);

    /// <summary>Returns how many unreferenced files were removed.</summary>
    public async Task<int> RemoveAsync(CancellationToken cancellationToken)
    {
        var cutoff = time.GetUtcNow().UtcDateTime - MinimumAge;
        files.DeleteTemporaryFiles(cutoff);
        var old = files.WrittenBefore(cutoff);
        if (old.Count == 0)
        {
            return 0;
        }

        // Every column that names a file belongs here. They are read in one statement, so a file that moves
        // from one table to another meanwhile is still seen.
        var referenced = (await db.StagedImages.Select(i => i.SourceFileId)
                .Concat(db.StagedImages.Select(i => i.FileId))
                .Concat(db.SavedImages.Select(i => i.FileId))
                .Concat(db.Documents.Select(d => d.FileId))
                .Concat(db.GeneratedPdfs.Select(p => p.FileId))
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToHashSet();
        // A database naming no file at all is more likely the wrong database than a reason to delete them all.
        if (referenced.Count == 0)
        {
            logger.LogWarning("{Count} stored files were kept because the database refers to no file", old.Count);
            return 0;
        }

        var unreferenced = old.Where(id => !referenced.Contains(id)).ToList();
        foreach (var id in unreferenced)
        {
            files.Delete(id);
        }

        if (unreferenced.Count > 0)
        {
            logger.LogInformation("Removed {Count} unreferenced files", unreferenced.Count);
        }

        return unreferenced.Count;
    }
}
