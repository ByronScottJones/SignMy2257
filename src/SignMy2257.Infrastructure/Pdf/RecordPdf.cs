using System.Globalization;
using System.IO.Compression;
using System.Text;
using KillerPdf.Engine.Authoring;
using KillerPdf.Engine.Fonts;
using QRCoder;
using SignMy2257.Core;

namespace SignMy2257.Infrastructure.Pdf;

/// <summary>A grayscale picture as raw samples, one byte per pixel.</summary>
public sealed record GrayImage(int Width, int Height, byte[] Pixels);

/// <summary>Lays out the performer record on Letter pages (REQ-PDF).</summary>
public sealed class RecordPdf
{
    public const string Title = RecordContent.Title;

    private const double PageWidth = 612;
    private const double PageHeight = 792;
    private const double Margin = 54;
    private const double ContentWidth = PageWidth - (2 * Margin);
    private const double LabelWidth = 150;
    private const double Body = 10;
    private const double Leading = 14;
    private const double Gap = 8;

    // The QR code sits at the top right of the first page, including its blank border.
    private const double CodeSize = 90;
    private const double SignatureWidth = 300;

    private readonly List<PdfContentStreamBuilder> _pages = [];
    private double _y;

    private RecordPdf()
    {
    }

    /// <param name="link">The address the QR code opens (REQ-PDF-8).</param>
    public static byte[] Create(
        Guid recordId, string link, SubmissionSnapshot record, IReadOnlyDictionary<DocumentKind, byte[]> photos,
        GrayImage signature)
    {
        var layout = new RecordPdf();
        layout.Write(link, record, photos, signature);
        return layout.Build(recordId);
    }

    private void Write(
        string link, SubmissionSnapshot record, IReadOnlyDictionary<DocumentKind, byte[]> photos, GrayImage signature)
    {
        NewPage();
        Header(link);

        Sections(RecordContent.Details(record));
        Sections(RecordContent.Agreements(record));
        Addendum(record.Addendum);
        Signature(record, signature);

        Photos(photos);
        Space(2 * Leading);
        Paragraph($"Generated {Time(record.SignedUtc)}");
    }

    private void Sections(IEnumerable<RecordSection> sections)
    {
        foreach (var section in sections)
        {
            Heading(section.Heading);
            foreach (var field in section.Fields)
            {
                Field(field.Label, field.Values);
            }

            foreach (var paragraph in section.Paragraphs)
            {
                Paragraph(paragraph);
            }
        }
    }

    /// <summary>The performer's own text, above the signature that covers it, keeping their line breaks.</summary>
    private void Addendum(string text)
    {
        if (text.Length == 0)
        {
            return;
        }

        Heading(RecordContent.AddendumHeading);
        foreach (var line in text.Split('\n'))
        {
            if (line.Length > 0)
            {
                Paragraph(line);
            }
            else
            {
                Space(Leading);
                _y -= Leading;
            }
        }
    }

    private void Header(string link)
    {
        var top = _y;
        QrCode(link, PageWidth - Margin - CodeSize, top - CodeSize);
        Lines(Title, PdfFonts.Bold, 16, 22);
        _y -= Leading;
        // The address is printed too, for a reader who cannot scan the code.
        var width = ContentWidth - CodeSize - Gap;
        foreach (var line in Wrap("Scan the code or visit:", PdfFonts.Regular, Body, width)
            .Concat(Wrap(link, PdfFonts.Regular, Body, width)))
        {
            _y -= Leading;
            Text(line, PdfFonts.Regular, Body, Margin);
        }

        _y = Math.Min(_y, top - CodeSize);
    }

    /// <summary>Draws the code as filled shapes, so it stays sharp at any size.</summary>
    private void QrCode(string link, double x, double y)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(link, QRCodeGenerator.ECCLevel.M);
        var rows = data.ModuleMatrix;
        var module = CodeSize / rows.Count;
        for (var row = 0; row < rows.Count; row++)
        {
            // Neighboring dark modules in a row are drawn as one shape.
            for (int column = 0, run = 0; column <= rows.Count; column++)
            {
                if (column < rows.Count && rows[row][column])
                {
                    run++;
                }
                else if (run > 0)
                {
                    Page.Rectangle(x + ((column - run) * module), y + ((rows.Count - row - 1) * module), run * module, module);
                    run = 0;
                }
            }
        }

        Page.Fill();
    }

    private void Signature(SubmissionSnapshot record, GrayImage signature)
    {
        var height = SignatureWidth * signature.Height / signature.Width;
        // The signature stays together with the name and time beneath it.
        Space(height + (5 * Leading));
        Heading(RecordContent.SignatureHeading);
        _y -= height + Gap;
        Page.DrawImage(
            PdfImage.FromGray(signature.Width, signature.Height, signature.Pixels, CompressionLevel.Optimal),
            Margin, _y, SignatureWidth, height);
        _y -= 4;
        Page.SetLineWidth(0.5).MoveTo(Margin, _y).LineTo(Margin + SignatureWidth, _y).Stroke();
        Paragraph($"Signed by {record.LegalName} on {Time(record.SignedUtc)}");
    }

    /// <summary>
    /// Puts every photo on one new page: two columns and two rows of quarter-page blocks, each with a header
    /// above its picture (REQ-PDF-2).
    /// </summary>
    private void Photos(IReadOnlyDictionary<DocumentKind, byte[]> photos)
    {
        NewPage();
        const double headerHeight = 18;
        // Room stays below the grid for the generation time.
        var blockWidth = (ContentWidth - Gap) / 2;
        var blockHeight = (_y - Margin - (2 * Leading) - Gap) / 2;
        var shown = new[]
        {
            (Kind: DocumentKind.IdFront, Caption: RecordContent.PhotoCaption(ImageKind.IdFront)),
            (Kind: DocumentKind.IdBack, Caption: RecordContent.PhotoCaption(ImageKind.IdBack)),
            (Kind: DocumentKind.Face, Caption: RecordContent.PhotoCaption(ImageKind.Face)),
        }.Where(photo => photos.ContainsKey(photo.Kind)).ToList();
        var top = _y;
        for (var i = 0; i < shown.Count; i++)
        {
            var x = Margin + ((i % 2) * (blockWidth + Gap));
            var blockTop = top - ((i / 2) * (blockHeight + Gap));
            var image = PdfImage.FromJpeg(photos[shown[i].Kind]);
            // The whole picture is shown with its own proportions.
            var scale = Math.Min(blockWidth / image.Width, (blockHeight - headerHeight) / image.Height);
            double width = image.Width * scale, height = image.Height * scale;
            Draw(Page, shown[i].Caption, PdfFonts.Bold, 12, x, blockTop - 12);
            Page.DrawImage(image, x, blockTop - headerHeight - height, width, height);
            _y = Math.Min(_y, blockTop - headerHeight - height);
        }
    }

    private PdfContentStreamBuilder Page => _pages[^1];

    private void NewPage()
    {
        _pages.Add(new PdfContentStreamBuilder());
        _y = PageHeight - Margin;
    }

    private void Space(double needed)
    {
        // Room is left below for the page number.
        if (_y - needed < Margin)
        {
            NewPage();
        }
    }

    private void Heading(string text)
    {
        // A heading is never left alone at the foot of a page.
        Space(4 * Leading);
        _y -= 8;
        Lines(text, PdfFonts.Bold, 12, 18);
    }

    private void Paragraph(string text) => Lines(text, PdfFonts.Regular, Body, Leading);

    private void Lines(string text, TrueTypeFont font, double size, double leading)
    {
        foreach (var line in Wrap(text, font, size, ContentWidth))
        {
            Space(leading);
            _y -= leading;
            Text(line, font, size, Margin);
        }
    }

    private void Field(string label, IReadOnlyList<string> values)
    {
        var lines = values.SelectMany(v => Wrap(v, PdfFonts.Regular, Body, ContentWidth - LabelWidth)).ToList();
        var labels = Wrap(label, PdfFonts.Bold, Body, LabelWidth - 8);
        for (var i = 0; i < Math.Max(lines.Count, labels.Count); i++)
        {
            Space(Leading);
            _y -= Leading;
            if (i < labels.Count)
            {
                Text(labels[i], PdfFonts.Bold, Body, Margin);
            }

            if (i < lines.Count)
            {
                Text(lines[i], PdfFonts.Regular, Body, Margin + LabelWidth);
            }
        }
    }

    private void Text(string text, TrueTypeFont font, double size, double x) => Draw(Page, text, font, size, x, _y);

    private static void Draw(PdfContentStreamBuilder page, string text, TrueTypeFont font, double size, double x, double y) =>
        page.BeginText().SetFont(font, size).MoveText(x, y).ShowUnicodeText(text).EndText();

    private static double Measure(string text, TrueTypeFont font, double size) =>
        text.EnumerateRunes().Sum(r => (double)font.GetPdfAdvanceWidth(font.GetGlyphId(r.Value))) * size / 1000;

    /// <summary>Breaks at spaces, and inside a word only when it is wider than the line, such as a long URL.</summary>
    private static List<string> Wrap(string text, TrueTypeFont font, double size, double width)
    {
        var lines = new List<string>();
        var line = new StringBuilder();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = line.Length == 0 ? word : $"{line} {word}";
            if (Measure(candidate, font, size) <= width)
            {
                line.Clear().Append(candidate);
                continue;
            }

            if (line.Length > 0)
            {
                lines.Add(line.ToString());
                line.Clear();
            }

            foreach (var rune in word.EnumerateRunes())
            {
                var next = line.ToString() + rune;
                if (line.Length > 0 && Measure(next, font, size) > width)
                {
                    lines.Add(line.ToString());
                    line.Clear();
                }

                line.Append(rune.ToString());
            }
        }

        if (line.Length > 0)
        {
            lines.Add(line.ToString());
        }

        return lines;
    }

    private byte[] Build(Guid recordId)
    {
        var document = new PdfDocumentBuilder();
        document.SetMetadata(new PdfDocumentMetadata { Title = Title, Language = "en" });
        for (var i = 0; i < _pages.Count; i++)
        {
            Draw(_pages[i], $"Record {recordId:D}", PdfFonts.Regular, 8, Margin, 30);
            var number = string.Create(CultureInfo.InvariantCulture, $"Page {i + 1} of {_pages.Count}");
            Draw(_pages[i], number, PdfFonts.Regular, 8, PageWidth - Margin - Measure(number, PdfFonts.Regular, 8), 30);
            document.AddPage(PageWidth, PageHeight, _pages[i]);
        }

        return document.Build();
    }

    private static string Time(DateTime utc) => utc.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
}
