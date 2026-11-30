using ImageMagick;
using SignMy2257.Infrastructure.Pdf;

namespace SignMy2257.Infrastructure.Images;

/// <summary>A clean signature: the stored PNG and its samples for the PDF.</summary>
public sealed record Signature(byte[] Png, GrayImage Samples);

/// <summary>Checks and re-encodes a drawn signature (REQ-SIG-3).</summary>
public static class SignatureProcessor
{
    public const int MaxBytes = 1_048_576;

    private const byte Ink = 200;
    private static readonly byte[] PngHeader = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];
    private const string Refusal = "Draw your signature again in the box.";

    /// <summary>Null when the upload is not an acceptable drawing.</summary>
    public static (Signature? Signature, string? Problem) Process(byte[]? upload)
    {
        if (upload is null || upload.Length == 0)
        {
            return (null, "Draw your signature in the box.");
        }

        if (upload.Length > MaxBytes || !upload.AsSpan().StartsWith(PngHeader))
        {
            return (null, Refusal);
        }

        try
        {
            var settings = new MagickReadSettings { Format = MagickFormat.Png };
            using var image = new MagickImage();
            image.Ping(upload, settings);
            if (image.Width is < 600 or > 2400 || image.Height is < 200 or > 800)
            {
                return (null, Refusal);
            }

            image.Read(upload, settings);
            image.BackgroundColor = MagickColors.White;
            image.Alpha(AlphaAction.Remove);
            image.Grayscale();
            image.Strip();

            int width = (int)image.Width, height = (int)image.Height;
            using var pixels = image.GetPixels();
            // An image that was read has pixels.
            var all = pixels.ToArray()!;
            var channels = (int)image.ChannelCount;
            var samples = new byte[width * height];
            int left = width, right = -1, top = height, bottom = -1;
            for (var i = 0; i < samples.Length; i++)
            {
                samples[i] = all[i * channels];
                if (samples[i] < Ink)
                {
                    int x = i % width, y = i / width;
                    (left, right) = (Math.Min(left, x), Math.Max(right, x));
                    (top, bottom) = (Math.Min(top, y), Math.Max(bottom, y));
                }
            }

            if (right - left < 99 || bottom - top < 19)
            {
                return (null, "Your signature is too small. Use more of the box.");
            }

            image.Format = MagickFormat.Png;
            return (new Signature(image.ToByteArray(), new GrayImage(width, height, samples)), null);
        }
        catch (MagickException)
        {
            return (null, Refusal);
        }
    }
}
