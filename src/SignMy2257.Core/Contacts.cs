using System.Net.Mail;
using System.Text.RegularExpressions;

namespace SignMy2257.Core;

public enum ContactKind
{
    Email = 1,
    Phone = 2,
    StageName = 3,
    SocialLink = 4,
}

/// <summary>
/// One entry in a person's profile. <paramref name="Value"/> is the address, number, stage name, or social
/// account name; the platform and web address apply to social links only.
/// </summary>
public sealed record ContactValue(string Value, string Platform = "", string Url = "");

public static partial class ContactRules
{
    /// <summary>The most entries of one kind that an account may hold.</summary>
    public const int MaxPerKind = PerformerDetails.MaxSocialAccounts;

    /// <summary>The stored form: trimmed text, and a phone number without spaces or hyphens.</summary>
    public static ContactValue Normalize(ContactKind kind, ContactValue entry)
    {
        var value = TextRules.Normalize(entry.Value);
        if (kind == ContactKind.Phone)
        {
            value = value.Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
        }

        return kind == ContactKind.SocialLink
            ? new(value, TextRules.Normalize(entry.Platform), TextRules.Normalize(entry.Url))
            : new(value);
    }

    /// <summary>Validates a normalized entry.</summary>
    public static IReadOnlyList<ValidationError> Validate(ContactKind kind, ContactValue entry)
    {
        var errors = new List<ValidationError>();
        const string field = nameof(ContactValue.Value);
        switch (kind)
        {
            case ContactKind.Email:
                TextRules.Check(errors, field, "Email address", entry.Value, 1, 254);
                if (errors.Count == 0
                    && !(MailAddress.TryCreate(entry.Value, out var parsed) && parsed.Address == entry.Value))
                {
                    errors.Add(new(field, "Enter a valid email address, such as name@example.com."));
                }

                break;
            case ContactKind.Phone:
                if (!PhoneNumber().IsMatch(entry.Value))
                {
                    errors.Add(new(field, "Enter the phone number with its country code: + and 8 to 15 digits."));
                }

                break;
            case ContactKind.StageName:
                TextRules.Check(errors, field, "Stage name", entry.Value, 1, 100);
                break;
            case ContactKind.SocialLink:
                TextRules.Check(errors, nameof(ContactValue.Platform), "Platform", entry.Platform, 1, 50);
                TextRules.Check(errors, field, "Account name", entry.Value, 1, 100);
                // The performer form writes an account as "platform, account, web address".
                if (entry.Platform.Contains(',', StringComparison.Ordinal))
                {
                    errors.Add(new(nameof(ContactValue.Platform), "Platform cannot contain a comma."));
                }

                if (entry.Value.Contains(',', StringComparison.Ordinal))
                {
                    errors.Add(new(field, "Account name cannot contain a comma."));
                }

                if (entry.Url.Length > 0 && !WebUrl.IsValid(entry.Url))
                {
                    errors.Add(new(nameof(ContactValue.Url),
                        "The web address must be an absolute http or https address of at most 2,000 characters."));
                }

                break;
            default:
                errors.Add(new(field, "Unknown kind of entry."));
                break;
        }

        return errors;
    }

    /// <summary>Whether two normalized entries of a kind are the same one, ignoring case.</summary>
    public static bool IsSame(ContactValue first, ContactValue second) =>
        string.Equals(first.Value, second.Value, StringComparison.OrdinalIgnoreCase)
        && string.Equals(first.Platform, second.Platform, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^\+[0-9]{8,15}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex PhoneNumber();
}
