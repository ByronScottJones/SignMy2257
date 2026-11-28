using System.Text;
using KillerPdf.Engine.Authoring;
using KillerPdf.Engine.Fonts;
using SignMy2257.Core;

namespace SignMy2257.Infrastructure.Pdf;

/// <summary>
/// Liberation Sans (SIL Open Font License 1.1), taken from the copy the PDF engine carries, and the check
/// that text can be printed with it.
/// </summary>
public static class PdfFonts
{
    private const string Prefix = "KillerPdf.Engine.Fonts.LiberationSans-";
    private static readonly Lazy<TrueTypeFont> RegularFont = new(() => Load("Regular"));
    private static readonly Lazy<TrueTypeFont> BoldFont = new(() => Load("Bold"));

    public static TrueTypeFont Regular => RegularFont.Value;
    public static TrueTypeFont Bold => BoldFont.Value;

    public static bool CanPrint(string text) => text.EnumerateRunes().All(rune =>
        !IsRightToLeft(rune.Value) && Regular.GetGlyphId(rune.Value) != 0 && Bold.GetGlyphId(rune.Value) != 0);

    /// <summary>Reports a field whose text the record could not show, so that nothing is silently lost.</summary>
    public static void Check(ICollection<ValidationError> errors, string field, string label, params IEnumerable<string> values)
    {
        if (!values.All(CanPrint))
        {
            errors.Add(new(field,
                $"{label} has characters that cannot be printed on the record. Use Latin, Greek, or Cyrillic letters, "
                + "such as the spelling on your identity document."));
        }
    }

    // The engine places letters left to right, which would reverse these scripts.
    private static bool IsRightToLeft(int c) =>
        c is >= 0x0590 and <= 0x08FF or >= 0xFB1D and <= 0xFDFF or >= 0xFE70 and <= 0xFEFF
            or >= 0x10800 and <= 0x10FFF or >= 0x1E800 and <= 0x1EFFF;

    private static TrueTypeFont Load(string style)
    {
        using var resource = typeof(PdfDocumentBuilder).Assembly.GetManifestResourceStream($"{Prefix}{style}.ttf")
            ?? throw new InvalidOperationException("The PDF engine no longer carries the Liberation Sans font.");
        using var copy = new MemoryStream();
        resource.CopyTo(copy);
        return TrueTypeFont.Load(copy.ToArray());
    }
}
