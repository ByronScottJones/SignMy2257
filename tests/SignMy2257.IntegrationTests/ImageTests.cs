using System.Buffers.Binary;
using System.IO.Compression;
using ImageMagick;
using SignMy2257.Infrastructure.Images;

namespace SignMy2257.IntegrationTests;

/// <summary>Synthetic pictures only; real identity documents are never used.</summary>
internal static class TestImages
{
    public static byte[] Jpeg(uint width, uint height) => Create(width, height, MagickFormat.Jpeg);

    public static byte[] Create(uint width, uint height, MagickFormat format)
    {
        using var image = new MagickImage(MagickColors.SteelBlue, width, height);
        image.Format = format;
        return image.ToByteArray();
    }

    /// <summary>A valid black grayscale PNG of any size, written without decoding pixels into memory.</summary>
    public static byte[] BlankPng(int width, int height)
    {
        using var pixels = new MemoryStream();
        using (var zlib = new ZLibStream(pixels, CompressionLevel.Optimal, leaveOpen: true))
        {
            // Each row is a filter byte followed by one byte per pixel.
            var row = new byte[width + 1];
            for (var y = 0; y < height; y++)
            {
                zlib.Write(row);
            }
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);
        Chunk(png, "IHDR"u8, header);
        Chunk(png, "IDAT"u8, pixels.ToArray());
        Chunk(png, "IEND"u8, []);
        return png.ToArray();
    }

    private static void Chunk(Stream png, ReadOnlySpan<byte> type, byte[] data)
    {
        byte[] body = [.. type, .. data];
        var number = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        png.Write(number);
        png.Write(body);
        var crc = uint.MaxValue;
        foreach (var value in body)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc >> 1) ^ (0xedb88320 & (0 - (crc & 1)));
            }
        }

        BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
        png.Write(number);
    }
}

public sealed class ImageTests
{
    private static Task<ImageOutcome> ProcessAsync(byte[] upload) =>
        ImageProcessor.ProcessAsync(upload, CancellationToken.None);

    [Theory]
    [InlineData(MagickFormat.Jpeg)]
    [InlineData(MagickFormat.Png)]
    public async Task Process_AcceptedFormat_ProducesJpeg(MagickFormat format)
    {
        var outcome = await ProcessAsync(TestImages.Create(1200, 800, format));

        outcome.Problem.Should().BeNull();
        new MagickImageInfo(outcome.Image!.Jpeg).Format.Should().Be(MagickFormat.Jpeg);
        (outcome.Image.Width, outcome.Image.Height).Should().Be((1200, 800));
    }

    [Fact]
    public async Task Process_Heic_IsDecoded()
    {
        var fixture = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "synthetic.heic"));

        var outcome = await ProcessAsync(fixture);

        outcome.Problem.Should().BeNull();
        (outcome.Image!.Width, outcome.Image.Height).Should().Be((1600, 1000));
    }

    [Theory]
    [InlineData(MagickFormat.Gif)]
    [InlineData(MagickFormat.Bmp)]
    [InlineData(MagickFormat.Tiff)]
    [InlineData(MagickFormat.WebP)]
    public async Task Process_OtherImageFormat_IsRefused(MagickFormat format) =>
        (await ProcessAsync(TestImages.Create(1200, 800, format))).Problem.Should().Contain("JPEG, PNG, or HEIC");

    [Theory]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"2000\" height=\"2000\"/>")]
    [InlineData("%!PS-Adobe-3.0")]
    [InlineData("")]
    public async Task Process_NotAnImage_IsRefused(string content) =>
        (await ProcessAsync(System.Text.Encoding.ASCII.GetBytes(content))).Image.Should().BeNull();

    [Fact]
    public async Task Process_DamagedImage_IsRefused() =>
        (await ProcessAsync([0xff, 0xd8, 0xff, 0x00, 0x01, 0x02])).Problem.Should().Contain("could not be read");

    [Theory]
    [InlineData(999, 600, false)]
    [InlineData(1000, 600, true)]
    [InlineData(600, 1000, true)]
    public async Task Process_LongerSide_MustReachTheMinimum(uint width, uint height, bool accepted) =>
        ((await ProcessAsync(TestImages.Jpeg(width, height))).Image is not null).Should().Be(accepted);

    [Theory]
    [InlineData(MagickFormat.Jpeg)]
    [InlineData(MagickFormat.Png)]
    public async Task Process_LargestPhonePhoto_IsAccepted(MagickFormat format)
    {
        // 48 million pixels, just under the limit.
        var outcome = await ProcessAsync(TestImages.Create(8000, 6000, format));

        outcome.Problem.Should().BeNull();
        (outcome.Image!.Width, outcome.Image.Height).Should().Be((2400, 1800));
    }

    [Fact]
    public async Task Process_TooManyPixels_IsRefused() =>
        (await ProcessAsync(TestImages.BlankPng(7100, 7100))).Problem.Should().Contain("50 million");

    [Fact]
    public async Task Process_TooManyBytes_IsRefused() =>
        (await ProcessAsync(new byte[ImageProcessor.MaxBytes + 1])).Problem.Should().Contain("10 MiB");

    [Fact]
    public async Task Process_LargeImage_IsScaledKeepingItsShape()
    {
        var outcome = await ProcessAsync(TestImages.Jpeg(4800, 3000));

        (outcome.Image!.Width, outcome.Image.Height).Should().Be((2400, 1500));
    }

    [Fact]
    public async Task Process_Metadata_IsAppliedThenRemoved()
    {
        using var source = new MagickImage(MagickColors.SteelBlue, 1200, 800);
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Orientation, (ushort)6);
        exif.SetValue(ExifTag.Model, "SecretCamera");
        source.SetProfile(exif);
        source.Orientation = ImageMagick.Orientation.RightTop;
        source.Comment = "SecretComment";
        source.Format = MagickFormat.Jpeg;

        var outcome = await ProcessAsync(source.ToByteArray());

        // Orientation 6 turns the picture a quarter turn.
        (outcome.Image!.Width, outcome.Image.Height).Should().Be((800, 1200));
        using var result = new MagickImage(outcome.Image.Jpeg);
        result.GetExifProfile().Should().BeNull();
        result.Comment.Should().BeNull();
        System.Text.Encoding.Latin1.GetString(outcome.Image.Jpeg).Should().NotContain("Secret");
    }
}
