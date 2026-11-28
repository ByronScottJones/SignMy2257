using System.Security.Cryptography;
using SignMy2257.Infrastructure.Security;
using SignMy2257.Infrastructure.Storage;

namespace SignMy2257.IntegrationTests;

public sealed class ChunkedEncryptionTests
{
    private static readonly EnvelopeCipher Cipher = new(RandomNumberGenerator.GetBytes(EnvelopeCipher.KeySize));

    private static byte[] Encrypt(byte[] content, int step = 100_000)
    {
        using var stored = new MemoryStream();
        using (var writer = new ChunkedEncryption.Writer(stored, Cipher, "test"))
        {
            for (var at = 0; at < content.Length; at += step)
            {
                writer.Write(content.AsSpan(at, Math.Min(step, content.Length - at)));
            }

            writer.Complete();
        }

        return stored.ToArray();
    }

    private static byte[] Decrypt(byte[] stored, string context = "test")
    {
        using var reader = new ChunkedEncryption.Reader(new MemoryStream(stored), Cipher, context);
        using var content = new MemoryStream();
        reader.CopyTo(content);
        return content.ToArray();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(ChunkedEncryption.ChunkSize)]
    [InlineData(ChunkedEncryption.ChunkSize + 1)]
    [InlineData((2 * ChunkedEncryption.ChunkSize) + 500)]
    public void Reader_AnyLength_ReturnsWhatWasWritten(int length)
    {
        var content = RandomNumberGenerator.GetBytes(length);

        Decrypt(Encrypt(content)).Should().Equal(content);
    }

    [Fact]
    public void Reader_Seek_ReadsAcrossParts()
    {
        var content = RandomNumberGenerator.GetBytes((2 * ChunkedEncryption.ChunkSize) + 500);
        using var reader = new ChunkedEncryption.Reader(new MemoryStream(Encrypt(content)), Cipher, "test");
        var read = new byte[1000];

        reader.Seek(ChunkedEncryption.ChunkSize - 500, SeekOrigin.Begin);
        reader.ReadExactly(read);

        reader.Length.Should().Be(content.Length);
        read.Should().Equal(content[(ChunkedEncryption.ChunkSize - 500)..(ChunkedEncryption.ChunkSize + 500)]);
    }

    [Theory]
    [InlineData("cut at a part boundary")]
    [InlineData("cut short")]
    [InlineData("altered")]
    [InlineData("reordered")]
    [InlineData("other context")]
    public void Reader_DamagedOrMovedContent_Throws(string damage)
    {
        var stored = Encrypt(new byte[(2 * ChunkedEncryption.ChunkSize) + 500]);
        const int Part = ChunkedEncryption.ChunkSize + EnvelopeCipher.Overhead;
        var context = "test";
        switch (damage)
        {
            case "cut at a part boundary":
                stored = stored[..(2 * Part)];
                break;
            case "cut short":
                stored = stored[..^1];
                break;
            case "altered":
                stored[^1] ^= 1;
                break;
            case "reordered":
                stored = [.. stored[Part..(2 * Part)], .. stored[..Part], .. stored[(2 * Part)..]];
                break;
            default:
                context = "other";
                break;
        }

        var read = () => Decrypt(stored, context);

        read.Should().Throw<CryptographicException>();
    }
}
