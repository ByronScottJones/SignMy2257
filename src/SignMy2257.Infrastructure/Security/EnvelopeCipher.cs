using System.Security.Cryptography;
using System.Text;

namespace SignMy2257.Infrastructure.Security;

/// <summary>
/// AES-256-GCM envelope encryption. Each value gets a random data key, which the master key wraps.
/// The context string is authenticated with both layers, so ciphertext cannot be moved elsewhere.
/// Layout: "SM1" | key nonce | key tag | wrapped key | data nonce | data tag | ciphertext.
/// </summary>
public sealed class EnvelopeCipher
{
    public const int KeySize = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int HeaderSize = 3 + NonceSize + TagSize + KeySize + NonceSize + TagSize;

    /// <summary>How much longer an encrypted value is than its content.</summary>
    public const int Overhead = HeaderSize;

    private static readonly byte[] Magic = "SM1"u8.ToArray();
    private readonly byte[] _masterKey;

    public EnvelopeCipher(byte[] masterKey)
    {
        if (masterKey.Length != KeySize)
        {
            throw new ArgumentException($"The master key must be {KeySize} bytes.", nameof(masterKey));
        }

        _masterKey = (byte[])masterKey.Clone();
    }

    /// <summary>Reads a file holding 32 random bytes in Base64.</summary>
    public static EnvelopeCipher FromKeyFile(string path)
    {
        byte[] key;
        try
        {
            key = Convert.FromBase64String(File.ReadAllText(path).Trim());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            throw new SetupException("SignMy2257:MasterKeyFile cannot be read as Base64.", ex);
        }

        return key.Length == KeySize
            ? new EnvelopeCipher(key)
            : throw new SetupException($"SignMy2257:MasterKeyFile must hold {KeySize} bytes in Base64.");
    }

    public byte[] Encrypt(ReadOnlySpan<byte> plaintext, string context)
    {
        var aad = Encoding.UTF8.GetBytes(context);
        var output = new byte[HeaderSize + plaintext.Length];
        var span = output.AsSpan();
        Magic.CopyTo(span);
        var keyNonce = span.Slice(3, NonceSize);
        var keyTag = span.Slice(3 + NonceSize, TagSize);
        var wrappedKey = span.Slice(3 + NonceSize + TagSize, KeySize);
        var dataNonce = span.Slice(3 + NonceSize + TagSize + KeySize, NonceSize);
        var dataTag = span.Slice(HeaderSize - TagSize, TagSize);

        var dataKey = RandomNumberGenerator.GetBytes(KeySize);
        try
        {
            RandomNumberGenerator.Fill(keyNonce);
            RandomNumberGenerator.Fill(dataNonce);
            using (var master = new AesGcm(_masterKey, TagSize))
            {
                master.Encrypt(keyNonce, dataKey, wrappedKey, keyTag, aad);
            }

            using var data = new AesGcm(dataKey, TagSize);
            data.Encrypt(dataNonce, plaintext, span[HeaderSize..], dataTag, aad);
            return output;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dataKey);
        }
    }

    /// <summary>Throws <see cref="CryptographicException"/> on a wrong key, wrong context, or altered data.</summary>
    public byte[] Decrypt(ReadOnlySpan<byte> input, string context)
    {
        if (input.Length < HeaderSize || !input[..3].SequenceEqual(Magic))
        {
            throw new CryptographicException("The encrypted value is not in a recognized format.");
        }

        var aad = Encoding.UTF8.GetBytes(context);
        var dataKey = new byte[KeySize];
        try
        {
            using (var master = new AesGcm(_masterKey, TagSize))
            {
                master.Decrypt(
                    input.Slice(3, NonceSize),
                    input.Slice(3 + NonceSize + TagSize, KeySize),
                    input.Slice(3 + NonceSize, TagSize),
                    dataKey,
                    aad);
            }

            var plaintext = new byte[input.Length - HeaderSize];
            using var data = new AesGcm(dataKey, TagSize);
            data.Decrypt(
                input.Slice(3 + NonceSize + TagSize + KeySize, NonceSize),
                input[HeaderSize..],
                input.Slice(HeaderSize - TagSize, TagSize),
                plaintext,
                aad);
            return plaintext;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dataKey);
        }
    }

    /// <summary>
    /// A hash that only the holder of the master key can compute. Each purpose uses its own derived key, so
    /// hashes made for one purpose mean nothing for another.
    /// </summary>
    public byte[] KeyedHash(ReadOnlySpan<byte> value, string purpose)
    {
        var key = HKDF.DeriveKey(HashAlgorithmName.SHA256, _masterKey, KeySize, info: Encoding.UTF8.GetBytes(purpose));
        try
        {
            return HMACSHA256.HashData(key, value);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public string Protect(string value, string context) =>
        Convert.ToBase64String(Encrypt(Encoding.UTF8.GetBytes(value), context));

    public string Unprotect(string value, string context) =>
        Encoding.UTF8.GetString(Decrypt(Convert.FromBase64String(value), context));
}
