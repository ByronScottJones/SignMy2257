using System.Buffers.Binary;
using System.IO.Compression;
using ImageMagick;
using ImageMagick.Drawing;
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
        // An accepted upload has an image.
        new MagickImageInfo(outcome.Image!.Jpeg).Format.Should().Be(MagickFormat.Jpeg);
        (outcome.Image.Width, outcome.Image.Height).Should().Be((1200, 800));
    }

    [Fact]
    public async Task Process_Heic_IsDecoded()
    {
        var fixture = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "synthetic.heic"));

        var outcome = await ProcessAsync(fixture);

        outcome.Problem.Should().BeNull();
        // An accepted upload has an image.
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
        // An accepted upload has an image.
        (outcome.Image!.Width, outcome.Image.Height).Should().Be((2400, 1800));
    }

    [Fact]
    public async Task Process_ManyLargePhotosAtOnce_AllSucceed()
    {
        var photo = TestImages.Jpeg(8000, 6000);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => ProcessAsync(photo))));

        outcomes.Should().OnlyContain(o => o.Problem == null);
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

        // An accepted upload has an image.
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
        // An accepted upload has an image.
        (outcome.Image!.Width, outcome.Image.Height).Should().Be((800, 1200));
        using var result = new MagickImage(outcome.Image.Jpeg);
        result.GetExifProfile().Should().BeNull();
        result.Comment.Should().BeNull();
        System.Text.Encoding.Latin1.GetString(outcome.Image.Jpeg).Should().NotContain("Secret");
    }

    private static async Task<MagickImage> EditedAsync(byte[] source, SignMy2257.Core.ImageEdit edit)
    {
        var outcome = await ImageProcessor.EditAsync(source, edit, CancellationToken.None);
        outcome.Problem.Should().BeNull();
        // An accepted upload has an image.
        return new MagickImage(outcome.Image!.Jpeg);
    }

    private static byte[] Pixel(MagickImage image, int x, int y)
    {
        using var pixels = image.GetPixels();
        // A gray picture has a single channel.
        return pixels.GetPixel(x, y).ToArray()!.Take(3).ToArray();
    }

    [Theory]
    [InlineData(0, 0, 100)]
    [InlineData(20, 0, 120)]
    [InlineData(-20, 0, 80)]
    // Contrast moves values away from, or toward, the middle gray.
    [InlineData(0, 50, 86)]
    [InlineData(0, -50, 114)]
    [InlineData(20, 50, 116)]
    public async Task Edit_BrightnessAndContrast_MatchTheBrowserPreview(int brightness, int contrast, int expected)
    {
        using var gray = new MagickImage(new MagickColor(100, 100, 100), 1200, 800);
        gray.Format = MagickFormat.Jpeg;
        gray.Quality = 100;

        using var result = await EditedAsync(gray.ToByteArray(),
            new() { Brightness = brightness, Contrast = contrast });

        Pixel(result, 600, 400).Should().OnlyContain(v => Math.Abs(v - expected) <= 2);
    }

    /// <summary>Four solid quarters: red, green, blue, and white, clockwise from the top left.</summary>
    private static byte[] Quarters()
    {
        using var canvas = new MagickImage(MagickColors.Red, 1600, 1200);
        void Paint(MagickColor color, int x, int y)
        {
            using var quarter = new MagickImage(color, 800, 600);
            canvas.Composite(quarter, x, y, CompositeOperator.Over);
        }

        Paint(MagickColors.Lime, 800, 0);
        Paint(MagickColors.Blue, 800, 600);
        Paint(MagickColors.White, 0, 600);
        canvas.Format = MagickFormat.Jpeg;
        canvas.Quality = 100;
        return canvas.ToByteArray();
    }

    [Fact]
    public async Task Edit_Rectangle_Crops()
    {
        using var result = await EditedAsync(Quarters(),
            new() { Corners = [new(0.5, 0), new(1, 0), new(1, 1), new(0.5, 1)] });

        (result.Width, result.Height).Should().Be((800u, 1200u));
        Pixel(result, 400, 300)[1].Should().BeGreaterThan(240);
        Pixel(result, 400, 900)[2].Should().BeGreaterThan(240);
    }

    [Fact]
    public async Task Edit_CornersStartingElsewhere_TurnTheImageUpright()
    {
        // Naming the top right first turns the picture a quarter turn counterclockwise.
        using var result = await EditedAsync(Quarters(),
            new() { Corners = [new(1, 0), new(1, 1), new(0, 1), new(0, 0)] });

        (result.Width, result.Height).Should().Be((1200u, 1600u));
        var topLeft = Pixel(result, 300, 400);
        (topLeft[0] < 20 && topLeft[1] > 240 && topLeft[2] < 20).Should().BeTrue("green moves to the top left");
    }

    [Fact]
    public async Task Edit_TiltedArea_IsStraightened()
    {
        // A dark card tilted on a white table.
        using var canvas = new MagickImage(MagickColors.White, 1600, 1200);
        new Drawables().FillColor(MagickColors.Black)
            .Polygon(new PointD(400, 200), new PointD(1300, 350), new PointD(1200, 950), new PointD(300, 800))
            .Draw(canvas);
        canvas.Format = MagickFormat.Jpeg;

        using var result = await EditedAsync(canvas.ToByteArray(), new()
        {
            Corners = [new(0.25, 200 / 1200.0), new(0.8125, 350 / 1200.0), new(0.75, 950 / 1200.0), new(0.1875, 800 / 1200.0)],
        });

        // Near every corner there is now only card.
        int width = (int)result.Width, height = (int)result.Height;
        foreach (var (x, y) in new[] { (8, 8), (width - 9, 8), (width - 9, height - 9), (8, height - 9) })
        {
            Pixel(result, x, y).Should().OnlyContain(v => v < 30);
        }
    }
}
