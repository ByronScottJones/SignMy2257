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

    public static bool CanOptOut(string kind) => !AlwaysSent.Contains(kind);

    /// <summary>The form of an address that is compared, so that spelling it differently changes nothing.</summary>
    public static string NormalizeAddress(string address) => TextRules.Normalize(address).ToLowerInvariant();
}
