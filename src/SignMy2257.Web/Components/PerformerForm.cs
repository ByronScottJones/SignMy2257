using System.Globalization;
using SignMy2257.Core;

namespace SignMy2257.Web.Components;

/// <summary>The mutable shape that the performer form binds to.</summary>
public static class PerformerForm
{
    public sealed class Input
    {
        public string? FirstName { get; set; }
        public bool NoFirstName { get; set; }
        public string? MiddleName { get; set; }
        public string? LastName { get; set; }
        public string? StageName { get; set; }

        /// <summary>One name per line.</summary>
        public string? OtherNames { get; set; }

        public bool NoOtherNames { get; set; }
        public string? DateOfBirth { get; set; }
        public CompanyForm.AddressInput Address { get; set; } = new();
        public string? IdType { get; set; }
        public string? IdNumber { get; set; }
        public string? IdCountry { get; set; }
        public string? IdExpiry { get; set; }

        /// <summary>One account per line: platform, account, and an optional URL, separated by commas.</summary>
        public string? SocialAccounts { get; set; }

        public bool AcceptDataHandling { get; set; }
        public bool Attest { get; set; }

        /// <summary>The drawing as a PNG data URL, filled in by the signature box.</summary>
        public string? Signature { get; set; }

        /// <summary>Identifies what the page showed, so that a change is noticed before signing counts.</summary>
        public string? Reviewed { get; set; }

        /// <summary>Keep these details in the signed-in performer's account.</summary>
        public bool SaveDetails { get; set; }

        /// <summary>Saved details as form values. Statements and the signature are never filled in.</summary>
        public static Input From(PerformerDetails d) => new()
        {
            FirstName = d.FirstName,
            NoFirstName = d.NoFirstName,
            MiddleName = d.MiddleName,
            LastName = d.LastName,
            StageName = d.StageName,
            OtherNames = string.Join('\n', d.OtherNames),
            NoOtherNames = d.NoOtherNames,
            DateOfBirth = d.DateOfBirth?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Address = CompanyForm.AddressInput.From(d.Address),
            IdType = d.IdType?.ToString(),
            IdNumber = d.IdNumber,
            IdCountry = d.IdCountry,
            IdExpiry = d.IdExpiry?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            SocialAccounts = string.Join('\n', d.SocialAccounts.Select(
                s => s.Url.Length > 0 ? $"{s.Platform}, {s.Account}, {s.Url}" : $"{s.Platform}, {s.Account}")),
        };

        public byte[]? SignatureImage()
        {
            const string prefix = "data:image/png;base64,";
            if (Signature?.StartsWith(prefix, StringComparison.Ordinal) != true)
            {
                return null;
            }

            var encoded = Signature.AsSpan(prefix.Length);
            var buffer = new byte[encoded.Length / 4 * 3 + 3];
            return Convert.TryFromBase64Chars(encoded, buffer, out var length) ? buffer[..length] : null;
        }

        public PerformerDetails ToDetails() => new()
        {
            FirstName = FirstName ?? "",
            NoFirstName = NoFirstName,
            MiddleName = MiddleName ?? "",
            LastName = LastName ?? "",
            StageName = StageName ?? "",
            OtherNames = Lines(OtherNames),
            NoOtherNames = NoOtherNames,
            DateOfBirth = Date(DateOfBirth),
            Address = Address.ToAddress(),
            IdType = Enum.TryParse<IdType>(IdType, out var type) ? type : null,
            IdNumber = IdNumber ?? "",
            IdCountry = IdCountry ?? "",
            IdExpiry = Date(IdExpiry),
            SocialAccounts = Lines(SocialAccounts).Select(Social).ToList(),
        };

        private static string[] Lines(string? value) =>
            (value ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        // Anything but yyyy-MM-dd is left empty and reported by validation.
        private static DateOnly? Date(string? value) =>
            DateOnly.TryParseExact(value?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : null;

        // A URL may itself contain commas, so only the first two separate.
        private static SocialAccount Social(string line)
        {
            var parts = line.Split(',', 3, StringSplitOptions.TrimEntries);
            return new(parts[0], parts.ElementAtOrDefault(1) ?? "", parts.ElementAtOrDefault(2) ?? "");
        }
    }
}
