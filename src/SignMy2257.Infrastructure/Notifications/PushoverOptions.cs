namespace SignMy2257.Infrastructure.Notifications;

/// <summary>
/// The "SignMy2257:Pushover" settings (ENGINEERING.md section 3). Notices are sent only when both secret files are
/// named; the token and the group key are read from those files and never held in settings.
/// </summary>
public sealed class PushoverOptions
{
    public const int DefaultHoneypotHits = 10;
    public const int DefaultHoneypotWindowMinutes = 10;
    public const int DefaultDailyLimit = 200;

    /// <summary>A file holding the Pushover application token.</summary>
    public string? TokenFile { get; set; }

    /// <summary>A file holding the Pushover group key that the administrators belong to.</summary>
    public string? GroupKeyFile { get; set; }

    /// <summary>Hits on decoy paths from one address, within the window, that raise a notice.</summary>
    public int HoneypotHits { get; set; } = DefaultHoneypotHits;

    public int HoneypotWindowMinutes { get; set; } = DefaultHoneypotWindowMinutes;

    /// <summary>The most notices sent in one UTC day, which keeps the free quota of 10,000 a month.</summary>
    public int DailyLimit { get; set; } = DefaultDailyLimit;

    public bool Enabled => !string.IsNullOrWhiteSpace(TokenFile) && !string.IsNullOrWhiteSpace(GroupKeyFile);

    /// <summary>Returns one message per invalid key. Values are never echoed.</summary>
    public IEnumerable<string> Validate(string section)
    {
        if (string.IsNullOrWhiteSpace(TokenFile) != string.IsNullOrWhiteSpace(GroupKeyFile))
        {
            yield return $"{section}:TokenFile and {section}:GroupKeyFile must be set together.";
        }

        if (!string.IsNullOrWhiteSpace(TokenFile) && !File.Exists(TokenFile))
        {
            yield return $"{section}:TokenFile must name a readable file.";
        }

        if (!string.IsNullOrWhiteSpace(GroupKeyFile) && !File.Exists(GroupKeyFile))
        {
            yield return $"{section}:GroupKeyFile must name a readable file.";
        }

        if (HoneypotHits is < 1 or > 10_000)
        {
            yield return $"{section}:HoneypotHits must be 1 to 10000.";
        }

        if (HoneypotWindowMinutes is < 1 or > 1_440)
        {
            yield return $"{section}:HoneypotWindowMinutes must be 1 to 1440.";
        }

        if (DailyLimit is < 1 or > 5_000)
        {
            yield return $"{section}:DailyLimit must be 1 to 5000.";
        }
    }
}
