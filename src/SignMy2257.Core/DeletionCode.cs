using System.Security.Cryptography;

namespace SignMy2257.Core;

/// <summary>The random code typed or pasted to confirm a permanent deletion (REQ-DATA-6).</summary>
public static class DeletionCode
{
    public const int Length = 6;

    // Letters and digits that are not mistaken for one another: no 0, O, 1, I, or L.
    public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    public static string Create() => RandomNumberGenerator.GetString(Alphabet, Length);

    /// <summary>Whether the entry is the code, ignoring case and surrounding space.</summary>
    public static bool Matches(string code, string? entry) =>
        code.Length == Length && string.Equals(code, entry?.Trim(), StringComparison.OrdinalIgnoreCase);
}
