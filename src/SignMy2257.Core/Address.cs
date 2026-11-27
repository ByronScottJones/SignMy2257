using System.Text.RegularExpressions;

namespace SignMy2257.Core;

/// <summary>A postal address as defined in ENGINEERING.md section 4.</summary>
public sealed record Address
{
    public string Line1 { get; init; } = string.Empty;
    public string Line2 { get; init; } = string.Empty;
    public string City { get; init; } = string.Empty;
    public string Region { get; init; } = string.Empty;
    public string PostalCode { get; init; } = string.Empty;
    public string Country { get; init; } = string.Empty;

    public Address Normalized() => new()
    {
        Line1 = TextRules.Normalize(Line1),
        Line2 = TextRules.Normalize(Line2),
        City = TextRules.Normalize(City),
        Region = TextRules.Normalize(Region),
        PostalCode = TextRules.Normalize(PostalCode),
        Country = TextRules.Normalize(Country).ToUpperInvariant(),
    };
}

public static partial class AddressRules
{
    /// <summary>Validates a normalized address.</summary>
    public static void Check(
        ICollection<ValidationError> errors, string field, string label, Address address, bool allowPostOfficeBox)
    {
        var regionRequired = address.Country is "US" or "CA" ? 1 : 0;

        TextRules.Check(errors, $"{field}.Line1", $"{label} line 1", address.Line1, 1, 200);
        TextRules.Check(errors, $"{field}.Line2", $"{label} line 2", address.Line2, 0, 200);
        TextRules.Check(errors, $"{field}.City", $"{label} city", address.City, 1, 100);
        TextRules.Check(errors, $"{field}.Region", $"{label} state or region", address.Region, regionRequired, 100);
        TextRules.Check(errors, $"{field}.PostalCode", $"{label} postal code", address.PostalCode, regionRequired, 20);

        if (!Countries.IsValid(address.Country))
        {
            errors.Add(new($"{field}.Country", $"{label} country must be a two-letter country code."));
        }

        if (!allowPostOfficeBox
            && (PostOfficeBox().IsMatch(address.Line1) || PostOfficeBox().IsMatch(address.Line2)))
        {
            errors.Add(new($"{field}.Line1", $"{label} must be a street address, not a PO box."));
        }
    }

    // Matches "PO Box 1", "P.O. Box 1", "Post Office Box 1" and a line starting "Box 1".
    [GeneratedRegex(
        @"\b(p\.?\s*o\.?\s*box|post\s+office\s+box)\s*#?\s*\d|^\s*box\s+\d",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100)]
    private static partial Regex PostOfficeBox();
}
