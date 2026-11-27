using ImageMagick;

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
    private const uint Quality = 90;

    private static readonly string[] HeifBrands = ["heic", "heix", "heim", "heis", "hevc", "hevx", "mif1", "msf1"];

    // Decoding is memory hungry, so only two uploads are processed at once.
    private static readonly SemaphoreSlim Gate = new(2);

    static ImageProcessor()
    {
        ResourceLimits.Memory = 512UL * 1024 * 1024;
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

            image.Strip();
            image.Format = MagickFormat.Jpeg;
            image.Quality = Quality;
            return new(new ProcessedImage(image.ToByteArray(), (int)image.Width, (int)image.Height), null);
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
