using SignMy2257.Infrastructure.Security;

namespace SignMy2257.Infrastructure.Storage;

/// <summary>Stores encrypted files whose paths come only from server-generated identifiers.</summary>
public sealed class EncryptedFileStore(DataDirectory data, EnvelopeCipher cipher)
{
    private const string Extension = ".bin";
    private const string TemporaryExtension = ".tmp";

    private readonly Lock _deletions = new();
    private readonly HashSet<Guid> _deferred = [];
    private int _holds;

    public async Task<Guid> SaveAsync(ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        await SaveAsync(id, content, cancellationToken).ConfigureAwait(false);
        return id;
    }

    /// <summary>Stores a file under a known identifier, replacing any there, to put back a removed file.</summary>
    internal async Task SaveAsync(Guid id, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var path = PathFor(id);
        DataDirectory.CreatePrivate(Path.GetDirectoryName(path) ?? data.Files);
        var temporary = path + TemporaryExtension;
        try
        {
            var encrypted = cipher.Encrypt(content.Span, Context(id));
            await File.WriteAllBytesAsync(temporary, encrypted, cancellationToken).ConfigureAwait(false);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public async Task<byte[]> ReadAsync(Guid id, CancellationToken cancellationToken)
    {
        var encrypted = await File.ReadAllBytesAsync(PathFor(id), cancellationToken).ConfigureAwait(false);
        return cipher.Decrypt(encrypted, Context(id));
    }

    /// <summary>
    /// Deletes a file; one that is already gone is not an error. Call it only after the database no longer
    /// refers to the file. While deletions are held, the file stays until the last hold ends.
    /// </summary>
    /// <summary>The size of a stored file's contents, or zero when there is no such file.</summary>
    public long Length(Guid id)
    {
        var file = new FileInfo(PathFor(id));
        return file.Exists ? Math.Max(0, file.Length - EnvelopeCipher.Overhead) : 0;
    }

    public void Delete(Guid id)
    {
        lock (_deletions)
        {
            if (_holds > 0)
            {
                _deferred.Add(id);
                return;
            }

            Remove(id);
        }
    }

    /// <summary>Keeps every file in place until the result is disposed, so a backup can copy a matching set.</summary>
    public IDisposable HoldDeletions()
    {
        lock (_deletions)
        {
            _holds++;
        }

        return new Hold(this);
    }

    /// <summary>The identifiers of stored files last written before the given time.</summary>
    public IReadOnlyList<Guid> WrittenBefore(DateTime cutoffUtc)
    {
        var found = new List<Guid>();
        foreach (var path in Files("*" + Extension))
        {
            // Only a file where this store would have put it counts; anything else is left alone.
            if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "D", out var id)
                && path == PathFor(id)
                && File.GetLastWriteTimeUtc(path) < cutoffUtc)
            {
                found.Add(id);
            }
        }

        return found;
    }

    /// <summary>Removes partly written files that an interrupted save left before the given time.</summary>
    public void DeleteTemporaryFiles(DateTime cutoffUtc)
    {
        foreach (var path in Files("*" + Extension + TemporaryExtension))
        {
            if (File.GetLastWriteTimeUtc(path) < cutoffUtc)
            {
                File.Delete(path);
            }
        }
    }

    public string PathFor(Guid id)
    {
        var name = id.ToString("D");
        return Path.Combine(data.Files, name[..2], name + Extension);
    }

    private IEnumerable<string> Files(string pattern) =>
        Directory.Exists(data.Files) ? Directory.EnumerateFiles(data.Files, pattern, SearchOption.AllDirectories) : [];

    private void Remove(Guid id)
    {
        var path = PathFor(id);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private void Release()
    {
        lock (_deletions)
        {
            if (--_holds > 0)
            {
                return;
            }

            foreach (var id in _deferred)
            {
                try
                {
                    Remove(id);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Nothing refers to the file, so the sweep of unreferenced files removes it later.
                }
            }

            _deferred.Clear();
        }
    }

    private static string Context(Guid id) => $"file:{id:D}";

    private sealed class Hold(EncryptedFileStore store) : IDisposable
    {
        private EncryptedFileStore? _store = store;

        public void Dispose() => Interlocked.Exchange(ref _store, null)?.Release();
    }
}
