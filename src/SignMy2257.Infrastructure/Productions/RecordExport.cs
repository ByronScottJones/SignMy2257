using System.Globalization;
using System.Net;
using System.Text;
using SignMy2257.Core;

namespace SignMy2257.Infrastructure.Productions;

/// <summary>One signed version of a record, as listed in a download.</summary>
public sealed record ExportedRecord(
    Guid SubmissionId,
    Guid ParticipationId,
    int Version,
    string Label,
    string LegalName,
    string StageName,
    DateTime SignedUtc,
    DateTime? ReviewedUtc,
    DateTime? RejectedUtc,
    Guid PdfFileId)
{
    /// <summary>Where the PDF sits in the ZIP: identifiers and numbers only (REQ-DATA-5).</summary>
    public string Path => PathOf(ParticipationId, Version);

    internal static string PathOf(Guid participationId, int version) =>
        string.Create(CultureInfo.InvariantCulture, $"records/{participationId:D}/v{version}.pdf");

    public string Status => RejectedUtc is { } rejected ? $"Rejected {RecordExport.Date(rejected)}"
        : ReviewedUtc is { } reviewed ? $"Reviewed {RecordExport.Date(reviewed)}"
        : "Not yet reviewed";
}

/// <summary>A production's records, ready to be written as a ZIP.</summary>
/// <param name="Producers">The producers as they are now, the primary first.</param>
public sealed record RecordExport(
    Guid ProductionId,
    ProductionDetails Production,
    IReadOnlyList<CompanyDetails> Producers,
    DateTime DeletionDueUtc,
    DateTime CreatedUtc,
    IReadOnlyList<ExportedRecord> Records)
{
    public const string IndexName = "index.html";

    /// <summary>Replaces the sentence about the deletion date, when a download is made for another reason.</summary>
    public string? Notice { get; init; }

    public string FileName => string.Create(
        CultureInfo.InvariantCulture, $"{ProductionId:D}_{CreatedUtc:yyyyMMdd'T'HHmmssfff'Z'}.zip");

    internal static string Date(DateTime utc) => utc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The page that opens from the unpacked ZIP: the production, then a table linking each PDF.</summary>
    public string Index()
    {
        var html = Start("Performer records");
        var notice = Notice
            ?? $"The service deletes this production on {Date(DeletionDueUtc)} unless it is updated.";
        html.Append(CultureInfo.InvariantCulture,
            $"<p>Downloaded {Date(CreatedUtc)} (UTC). {WebUtility.HtmlEncode(notice)} ")
            .Append("Laws can require you to keep records longer. Keeping them is your responsibility.</p>\n")
            .Append("<p>These files are not encrypted and hold identity documents. Store them securely.</p>\n");

        html.Append("<h2>Production</h2>\n<p>These are the details now. Each PDF holds the details as signed.</p>\n<dl>\n");
        Item(html, "Title", Production.Title);
        Item(html, "Identifier", Production.Identifier);
        Item(html, "Date of original production", Production.OriginalDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Item(html, "Location", Production.Location);
        foreach (var url in Production.Urls)
        {
            Item(html, "URL", url);
        }

        for (var i = 0; i < Producers.Count; i++)
        {
            var producer = Producers[i];
            Item(html, i == 0 ? "Primary producer" : "Co-producer", producer.LegalName);
            Item(html, "Producer contact", producer.ContactLegalName);
            Item(html, "Producer address", Text(producer.Address));
            Item(html, "Custodian of records", $"{producer.CustodianName}, {producer.CustodianTitle}");
            Item(html, "Custodian address", Text(producer.CustodianAddress));
        }

        html.Append("</dl>\n<h2>Completed forms</h2>\n");
        if (Records.Count == 0)
        {
            html.Append("<p>This production has no completed forms.</p>\n");
        }
        else
        {
            html.Append("<div class=\"table\"><table>\n<thead><tr><th>Your label</th><th>Legal name</th><th>Stage name</th>")
                .Append("<th>Version</th><th>Status</th><th>Signed (UTC)</th><th>Record</th></tr></thead>\n<tbody>\n");
            foreach (var record in Records)
            {
                html.Append("<tr>");
                foreach (var value in new[]
                {
                    record.Label, record.LegalName, record.StageName,
                    record.Version.ToString(CultureInfo.InvariantCulture), record.Status,
                    record.SignedUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                })
                {
                    html.Append("<td>").Append(WebUtility.HtmlEncode(value)).Append("</td>");
                }

                html.Append(CultureInfo.InvariantCulture, $"<td><a href=\"{record.Path}\">PDF</a></td></tr>\n");
            }

            html.Append("</tbody>\n</table></div>\n");
        }

        return html.Append("</body>\n</html>\n").ToString();
    }

    /// <summary>The opening of an index page, up to and including its heading. The title is fixed text.</summary>
    internal static StringBuilder Start(string title) => new StringBuilder("""
        <!doctype html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'">
        <style>
        body { font-family: system-ui, sans-serif; line-height: 1.5; margin: 1rem auto; max-width: 70rem; padding: 0 1rem; }
        dt { font-weight: 600; }
        dd { margin: 0 0 0.5rem; overflow-wrap: anywhere; }
        .table { overflow-x: auto; }
        table { border-collapse: collapse; width: 100%; }
        th, td { border: 1px solid #888; padding: 0.4rem 0.6rem; text-align: left; vertical-align: top; }
        </style>

        """)
        .Append(CultureInfo.InvariantCulture, $"<title>{title}</title>\n</head>\n<body>\n<h1>{title}</h1>\n");

    private static void Item(StringBuilder html, string term, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            html.Append("<dt>").Append(term).Append("</dt><dd>").Append(WebUtility.HtmlEncode(value)).Append("</dd>\n");
        }
    }

    private static string Text(Address address) => string.Join(", ", new[]
    {
        address.Line1, address.Line2, address.City, address.Region, address.PostalCode, address.Country,
    }.Where(part => part.Length > 0));
}
