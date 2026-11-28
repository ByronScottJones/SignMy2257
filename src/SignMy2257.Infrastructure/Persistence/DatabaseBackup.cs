using Microsoft.Data.Sqlite;
using SignMy2257.Infrastructure.Storage;

namespace SignMy2257.Infrastructure.Persistence;

/// <summary>Database copies made before migrations and once a day (ENGINEERING.md section 6).</summary>
public sealed class DatabaseBackup(DataDirectory data, EncryptedFileStore files, TimeProvider time)
{
    public const int DailyCopiesKept = 14;

    /// <summary>Copies the live database and checks the copy's integrity.</summary>
    public void CopyDatabase(string destination)
    {
        using var source = Open(data.Database, SqliteOpenMode.ReadWrite);
        using var target = Open(destination, SqliteOpenMode.ReadWriteCreate);
        source.BackupDatabase(target);
        using var check = target.CreateCommand();
        check.CommandText = "PRAGMA integrity_check";
        if (check.ExecuteScalar() as string != "ok")
        {
            throw new SetupException("A database backup failed its integrity check.");
        }
    }

    /// <summary>Makes today's copy of the database, files, and keys if it does not exist yet.</summary>
    /// <param name="databaseCopied">Runs between the database and file copies, for tests.</param>
    public bool RunDaily(Action? databaseCopied = null)
    {
        var daily = Path.Combine(data.Backups, "daily");
        var today = Path.Combine(daily, time.GetUtcNow().ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture));
        if (Directory.Exists(today))
        {
            return false;
        }

        DataDirectory.CreatePrivate(daily);
        var partial = today + ".partial";
        if (Directory.Exists(partial))
        {
            Directory.Delete(partial, recursive: true);
        }

        DataDirectory.CreatePrivate(partial);
        // The database goes first, and no file is deleted until the files are copied: file contents never
        // change, so the copy holds every file the database copy names.
        using (files.HoldDeletions())
        {
            CopyDatabase(Path.Combine(partial, Path.GetFileName(data.Database)));
            databaseCopied?.Invoke();
            CopyDirectory(data.Files, Path.Combine(partial, "files"));
        }

        CopyDirectory(data.Keys, Path.Combine(partial, "keys"));
        CopyDirectory(data.Closures, Path.Combine(partial, "closures"));
        Directory.Move(partial, today);

        var expired = Directory.GetDirectories(daily)
            .Where(d => !d.EndsWith(".partial", StringComparison.Ordinal))
            .OrderDescending(StringComparer.Ordinal)
            .Skip(DailyCopiesKept);
        foreach (var directory in expired)
        {
            Directory.Delete(directory, recursive: true);
        }

        return true;
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        // Pooling is off so that the backup file is closed as soon as the copy ends.
        var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    private static void CopyDirectory(string source, string destination)
    {
        DataDirectory.CreatePrivate(destination);
        if (!Directory.Exists(source))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            if (file.EndsWith(".tmp", StringComparison.Ordinal))
            {
                continue;
            }

            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            DataDirectory.CreatePrivate(Path.GetDirectoryName(target) ?? destination);
            try
            {
                File.Copy(file, target);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException
                && source.EndsWith("closures", StringComparison.Ordinal))
            {
                // A cancelled or expired closure removed its files during the copy.
            }
        }
    }
}
