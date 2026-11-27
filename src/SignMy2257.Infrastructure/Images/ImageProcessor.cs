using ImageMagick;
using SignMy2257.Core;

namespace SignMy2257.Infrastructure.Images;

public sealed record ProcessedImage(byte[] Jpeg, int Width, int Height);

/// <summary>Either the processed image or the reason it was refused.</summary>
public sealed record ImageOutcome(ProcessedImage? Image, string? Problem)
{
    public static ImageOutcome Refused(string problem) => new(null, problem);
}

/// <summary>Turns an untrusted upload into a clean JPEG (REQ-IMG-3 to REQ-IMG-5).</summary>
public static class ImageProcessor
{
    public const int MaxBytes = 10_485_760;
    public const int MinLongSide = 1000;
    public const long MaxPixels = 50_000_000;
    public const int MaxStoredSide = 2400;

    /// <summary>The smallest longer side that a crop may leave.</summary>
    public const int MinCroppedSide = 600;
    private const uint Quality = 90;

    private static readonly string[] HeifBrands = ["heic", "heix", "heim", "heis", "hevc", "hevx", "mif1", "msf1"];

    // Decoding is memory hungry and the library's limit is shared by the whole process, so images are
    // processed one at a time. A 50 million pixel photo needs a few hundred MiB.
    private static readonly SemaphoreSlim Gate = new(1);

    static ImageProcessor()
    {
        ResourceLimits.Memory = 1024UL * 1024 * 1024;
        // Pixels must never spill to unencrypted files on disk.
        ResourceLimits.Disk = 0;
    }

    public static async Task<ImageOutcome> ProcessAsync(byte[] upload, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return Process(upload);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Applies crop and adjustments to an image this class produced.</summary>
    public static async Task<ImageOutcome> EditAsync(byte[] source, ImageEdit edit, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return Edit(source, edit);
        }
        finally
        {
            Gate.Release();
        }
    }

    private static ImageOutcome Edit(byte[] source, ImageEdit edit)
    {
        using var image = new MagickImage(source, new MagickReadSettings { Format = MagickFormat.Jpeg });
        var corners = edit.Corners.Select(c => (X: c.X * image.Width, Y: c.Y * image.Height)).ToArray();
        static double Length((double X, double Y) a, (double X, double Y) b) => double.Hypot(a.X - b.X, a.Y - b.Y);
        var width = Math.Round(Math.Max(Length(corners[0], corners[1]), Length(corners[3], corners[2])));
        var height = Math.Round(Math.Max(Length(corners[0], corners[3]), Length(corners[1], corners[2])));
        if (Math.Max(width, height) < MinCroppedSide || Math.Min(width, height) < 1)
        {
            return ImageOutcome.Refused(
                $"The cropped area is too small: its longer side must be at least {MinCroppedSide} pixels.");
        }

        // Each source corner is mapped to the matching corner of an upright rectangle.
        (double X, double Y)[] target = [(0, 0), (width, 0), (width, height), (0, height)];
        var mapping = corners.Zip(target, (from, to) => new[] { from.X, from.Y, to.X, to.Y }).SelectMany(x => x).ToArray();
        var settings = new DistortSettings(DistortMethod.Perspective)
        {
            Viewport = new MagickGeometry(0, 0, (uint)width, (uint)height),
        };
        image.Distort(settings, mapping);
        image.ResetPage();

        // The same two steps, in the same order, as the browser's preview filters.
        if (edit.Brightness != 0)
        {
            image.Evaluate(Channels.RGB, EvaluateOperator.Multiply, 1 + (edit.Brightness / 100.0));
        }

        if (edit.Contrast != 0)
        {
            var gain = 1 + (edit.Contrast / 100.0);
            var shift = 0.5 * (1 - gain);
            image.ColorMatrix(new MagickColorMatrix(6,
                gain, 0, 0, 0, 0, shift,
                0, gain, 0, 0, 0, shift,
                0, 0, gain, 0, 0, shift,
                0, 0, 0, 1, 0, 0,
                0, 0, 0, 0, 1, 0,
                0, 0, 0, 0, 0, 1));
        }

        if (Math.Max(image.Width, image.Height) > MaxStoredSide)
        {
            image.Resize(MaxStoredSide, MaxStoredSide);
        }

        return new(Encode(image), null);
    }

    private static ProcessedImage Encode(MagickImage image)
    {
        image.Strip();
        image.Format = MagickFormat.Jpeg;
        image.Quality = Quality;
        return new(image.ToByteArray(), (int)image.Width, (int)image.Height);
    }

    private static ImageOutcome Process(byte[] upload)
    {
        if (upload.Length > MaxBytes)
        {
            return ImageOutcome.Refused("The file is larger than 10 MiB.");
        }

        if (Detect(upload) is not { } format)
        {
            return ImageOutcome.Refused("Use a JPEG, PNG, or HEIC image.");
        }

        try
        {
            // Naming the format stops ImageMagick from choosing any other decoder.
            var settings = new MagickReadSettings { Format = format };
            using var image = new MagickImage();
            image.Ping(upload, settings);
            if ((long)image.Width * image.Height > MaxPixels)
            {
                return ImageOutcome.Refused("The image has more than 50 million pixels.");
            }

            if (Math.Max(image.Width, image.Height) < MinLongSide)
            {
                return ImageOutcome.Refused($"The image is too small: its longer side must be at least {MinLongSide} pixels.");
            }

            image.Read(upload, settings);
            image.AutoOrient();
            if (image.GetColorProfile() is not null)
            {
                image.TransformColorSpace(ColorProfiles.SRGB);
            }
            else if (image.ColorSpace == ColorSpace.CMYK)
            {
                image.ColorSpace = ColorSpace.sRGB;
            }

            image.BackgroundColor = MagickColors.White;
            image.Alpha(AlphaAction.Remove);
            if (Math.Max(image.Width, image.Height) > MaxStoredSide)
            {
                // The aspect ratio is kept, so only the longer side reaches the limit.
                image.Resize(MaxStoredSide, MaxStoredSide);
            }

            return new(Encode(image), null);
        }
        catch (MagickException)
        {
            return ImageOutcome.Refused("The file could not be read as an image.");
        }
    }

    /// <summary>The format shown by the first bytes, whatever the file is called.</summary>
    private static MagickFormat? Detect(ReadOnlySpan<byte> content)
    {
        if (content.StartsWith((ReadOnlySpan<byte>)[0xff, 0xd8, 0xff]))
        {
            return MagickFormat.Jpeg;
        }

        if (content.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]))
        {
            return MagickFormat.Png;
        }

        if (content.Length >= 12 && content[4..8].SequenceEqual("ftyp"u8)
            && HeifBrands.Contains(System.Text.Encoding.ASCII.GetString(content[8..12])))
        {
            return MagickFormat.Heic;
        }

        return null;
    }
}
