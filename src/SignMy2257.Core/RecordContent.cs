using System.Globalization;

namespace SignMy2257.Core;

/// <summary>A labelled value on the record. There is always at least one line to show.</summary>
public sealed record RecordField(string Label, IReadOnlyList<string> Values);

public sealed record RecordSection(string Heading)
{
    public IReadOnlyList<RecordField> Fields { get; init; } = [];
    public IReadOnlyList<string> Paragraphs { get; init; } = [];
}

/// <summary>
/// The wording and order of a performer record. The page shown before signing and the PDF are both drawn
/// from this, so that a performer signs what they were shown (REQ-PERF-12).
/// </summary>
public static class RecordContent
{
    public const string Title = "18 U.S.C. § 2257 Performer Record";
    public const string AddendumHeading = "Addendum, written by the performer";
    public const string SignatureHeading = "Performer signature";
    public const int MaxAddendum = 2000;

    /// <summary>The producers, the production, the performer, and the identity document.</summary>
    public static IReadOnlyList<RecordSection> Details(SubmissionSnapshot record)
    {
        var sections = record.Producers.Select((producer, i) => new RecordSection(i == 0 ? "Producer" : "Co-producer")
        {
            Fields =
            [
                Field("Legal name", producer.LegalName),
                Field("Contact legal name", producer.ContactLegalName),
                Field("Address", Format(producer.Address)),
                Field("Custodian of records", producer.CustodianName),
                Field("Custodian title", producer.CustodianTitle),
                Field("Custodian address", Format(producer.CustodianAddress)),
            ],
        }).ToList();

        var production = record.Production;
        sections.Add(new("Production")
        {
            Fields =
            [
                Field("Title", production.Title),
                Field("Identifier", production.Identifier),
                Field("Date of original production", Date(production.OriginalDate)),
                Field("Location", production.Location),
                Field("URLs", [.. production.Urls]),
            ],
        });

        var performer = record.Performer;
        sections.Add(new("Performer")
        {
            Fields =
            [
                Field("First legal name", performer.NoFirstName ? "No first name" : performer.FirstName),
                Field("Middle name", performer.MiddleName),
                Field("Last legal name", performer.LastName),
                Field("Stage name", performer.StageName),
                Field("Every other name used", [.. performer.OtherNames]),
                Field("Date of birth", Date(performer.DateOfBirth)),
                Field("Home address", Format(performer.Address)),
                Field("Social media", [.. performer.SocialAccounts.Select(
                    s => string.Join(", ", new[] { s.Platform, s.Account, s.Url }.Where(v => v.Length > 0)))]),
            ],
        });

        sections.Add(new("Identity document")
        {
            Fields =
            [
                Field("Type", performer.IdType switch
                {
                    IdType.Passport => "Passport",
                    IdType.DriverLicense => "Driver license",
                    _ => "National ID card",
                }),
                Field("Number", performer.IdNumber),
                Field("Issuing country", performer.IdCountry),
                Field("Expiry date", Date(performer.IdExpiry)),
            ],
        });
        return sections;
    }

    /// <summary>The statements the performer accepts.</summary>
    public static IReadOnlyList<RecordSection> Agreements(SubmissionSnapshot record) =>
    [
        new("Data handling statement, accepted by the performer") { Paragraphs = record.DataHandling },
        new("Attestation, certified by the performer")
        {
            Paragraphs =
            [
                .. record.Attestation.Select(statement => "• " + statement),
                $"Statement version: {record.StatementVersion}",
            ],
        },
    ];

    public static string PhotoCaption(ImageKind kind) => kind switch
    {
        ImageKind.IdFront => "ID front",
        ImageKind.IdBack => "ID back",
        _ => "Face with ID",
    };

    private static RecordField Field(string label, params string[] values)
    {
        var shown = values.Where(v => v.Length > 0).ToList();
        return new(label, shown.Count > 0 ? shown : ["None"]);
    }

    private static string Format(Address a) =>
        string.Join(", ", new[] { a.Line1, a.Line2, a.City, a.Region, a.PostalCode, a.Country }.Where(part => part.Length > 0));

    private static string Date(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
}
