using SignMy2257.Infrastructure.Security;

namespace SignMy2257.Infrastructure.Storage;

/// <summary>Stores encrypted files whose paths come only from server-generated identifiers.</summary>
public sealed class EncryptedFileStore(DataDirectory data, EnvelopeCipher cipher)
{
    public async Task<Guid> SaveAsync(ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        var path = PathFor(id);
        DataDirectory.CreatePrivate(Path.GetDirectoryName(path) ?? data.Files);
        var temporary = path + ".tmp";
        try
        {
            var encrypted = cipher.Encrypt(content.Span, Context(id));
            await File.WriteAllBytesAsync(temporary, encrypted, cancellationToken).ConfigureAwait(false);
            File.Move(temporary, path);
            return id;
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

    /// <summary>Deletes a file; one that is already gone is not an error.</summary>
    public void Delete(Guid id)
    {
        var path = PathFor(id);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    public string PathFor(Guid id)
    {
        var name = id.ToString("D");
        return Path.Combine(data.Files, name[..2], name + ".bin");
    }

    private static string Context(Guid id) => $"file:{id:D}";
}
