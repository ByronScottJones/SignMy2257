using System.Security.Cryptography;
using SignMy2257.Infrastructure.Security;

namespace SignMy2257.Infrastructure.Storage;

/// <summary>The one directory that holds everything persistent (ENGINEERING.md section 4).</summary>
public sealed class DataDirectory(string root)
{
    private const string KeyCheckContext = "key-check";
    private const string KeyCheckValue = "SignMy2257";

    public string Root { get; } = Path.GetFullPath(root);
    public string Database => Path.Combine(Root, "signmy2257.db");
    public string Files => Path.Combine(Root, "files");
    public string Keys => Path.Combine(Root, "keys");
    public string Backups => Path.Combine(Root, "backups");

    /// <summary>Text logs written for tools on the host, such as fail2ban; the daily backup leaves them out.</summary>
    public string Logs => Path.Combine(Root, "logs");

    /// <summary>One folder for each closed or closing company.</summary>
    public string Closures => Path.Combine(Root, "closures");

    /// <summary>Creates the layout and proves the directory is writable.</summary>
    public void Prepare()
    {
        try
        {
            foreach (var directory in new[] { Root, Files, Keys, Backups, Closures, Logs })
            {
                CreatePrivate(directory);
            }

            var probe = Path.Combine(Root, $".write-{Guid.NewGuid():N}");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SetupException("The data directory is not writable.", ex);
        }
    }

    /// <summary>Holds an exclusive lock so that a second instance cannot use this directory.</summary>
    public IDisposable AcquireInstanceLock()
    {
        try
        {
            return new FileStream(Path.Combine(Root, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException ex)
        {
            throw new SetupException("Another instance is using the data directory.", ex);
        }
    }

    /// <summary>Records an encrypted marker on first use and rejects a different key afterwards.</summary>
    public void VerifyKey(EnvelopeCipher cipher)
    {
        var path = Path.Combine(Keys, "keycheck.bin");
        if (!File.Exists(path))
        {
            // A database without a marker means the volume is damaged; never adopt a new key for it.
            if (File.Exists(Database))
            {
                throw new SetupException("The key check file is missing although a database exists.");
            }

            File.WriteAllText(path, cipher.Protect(KeyCheckValue, KeyCheckContext));
            return;
        }

        try
        {
            if (cipher.Unprotect(File.ReadAllText(path), KeyCheckContext) != KeyCheckValue)
            {
                throw new SetupException("The master key does not match this data directory.");
            }
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            throw new SetupException("The master key does not match this data directory.", ex);
        }
    }

    /// <summary>True when the path, or a parent below "/", appears as a mount point in mountinfo.</summary>
    public static bool IsOnMountedVolume(IEnumerable<string> mountInfo, string path)
    {
        // Field five of each /proc/self/mountinfo line is the mount point.
        var mounts = mountInfo
            .Select(line => line.Split(' '))
            .Where(fields => fields.Length > 4)
            .Select(fields => fields[4].Replace("\\040", " "))
            .Where(mount => mount != "/")
            .ToList();
        var full = path.TrimEnd('/');
        return mounts.Any(mount => full == mount || full.StartsWith(mount + "/", StringComparison.Ordinal));
    }

    internal static void CreatePrivate(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}
