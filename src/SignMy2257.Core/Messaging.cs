using System.Net.Mail;

namespace SignMy2257.Core;

/// <summary>Which messages a recipient can refuse (REQ-MSG-7).</summary>
public static class MessagePolicy
{
    // Account access and security messages, member invitations, and deletion warnings. A kind that is not
    // listed here can be refused, so a new kind of message carries the opt-out link unless it is added.
    private static readonly HashSet<string> AlwaysSent = new(StringComparer.Ordinal)
    {
        "account-confirm",
        "account-reset",
        "account-exists",
        "account-deleted",
        "security-notice",
        "member-invitation",
        "deletion-warning",
    };

    public const string Invitation = "performer-invitation";
    public const string Reminder = "performer-reminder";
    public const string Completion = "form-submitted";

    /// <summary>Invitations and reminders one address can receive within <see cref="RecipientWindow"/> (REQ-MSG-6).</summary>
    public const int RecipientLimit = 3;

    public static readonly TimeSpan RecipientWindow = TimeSpan.FromHours(24);

    /// <summary>The kinds that count against a company's monthly email limit (REQ-MSG-1).</summary>
    public static readonly IReadOnlyList<string> ProducerInitiated = [Invitation, Reminder, Completion];

    public static bool CanOptOut(string kind) => !AlwaysSent.Contains(kind);

    /// <summary>00:00 UTC on the first day of the month, when the monthly count starts again.</summary>
    public static DateTime MonthStartUtc(DateTime nowUtc) => new(nowUtc.Year, nowUtc.Month, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>A bare address of at most 254 characters, without a display name.</summary>
    public static bool IsAddress(string text) =>
        text.Length <= 254 && MailAddress.TryCreate(text, out var parsed) && parsed.Address == text;

    /// <summary>The form of an address that is compared, so that spelling it differently changes nothing.</summary>
    public static string NormalizeAddress(string address) => TextRules.Normalize(address).ToLowerInvariant();
}
