using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SignMy2257.Infrastructure.Storage;

namespace SignMy2257.Infrastructure.Persistence;

/// <summary>Applies migrations at startup, after a verified copy of any existing database.</summary>
public sealed class DatabaseInitializer(
    AppDbContext db, DataDirectory data, DatabaseBackup backup, TimeProvider time, ILogger<DatabaseInitializer> logger)
{
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var existed = File.Exists(data.Database);
        if (existed)
        {
            var applied = await db.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false);
            if (applied.Except(db.Database.GetMigrations()).Any())
            {
                throw new SetupException("The database is newer than this application.");
            }
        }

        var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).ToList();
        if (pending.Count > 0)
        {
            if (existed)
            {
                var stamp = time.GetUtcNow().ToString("yyyyMMddTHHmmssfffZ", System.Globalization.CultureInfo.InvariantCulture);
                backup.CopyDatabase(Path.Combine(data.Backups, $"pre-migration-{stamp}.db"));
            }

            await db.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            logger.LogInformation("Applied {Count} database migrations", pending.Count);
        }

        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL", cancellationToken).ConfigureAwait(false);
    }
}
