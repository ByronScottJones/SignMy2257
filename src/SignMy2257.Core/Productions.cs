namespace SignMy2257.Core;

/// <summary>The production fields a producer enters (ENGINEERING.md section 4).</summary>
public sealed record ProductionDetails
{
    public const int MaxUrls = 50;
    public static readonly DateOnly EarliestDate = new(1990, 1, 1);

    public string Title { get; init; } = string.Empty;
    public string Identifier { get; init; } = string.Empty;
    public DateOnly? OriginalDate { get; init; }
    public string Location { get; init; } = string.Empty;
    public IReadOnlyList<string> Urls { get; init; } = [];

    public ProductionDetails Normalized() => this with
    {
        Title = TextRules.Normalize(Title),
        Identifier = TextRules.Normalize(Identifier),
        Location = TextRules.Normalize(Location),
        Urls = Urls.Select(TextRules.Normalize).Where(url => url.Length > 0).ToList(),
    };

    /// <summary>Validates normalized details and reports every error together.</summary>
    public IReadOnlyList<ValidationError> Validate(DateOnly today)
    {
        var errors = new List<ValidationError>();
        TextRules.Check(errors, nameof(Title), "Production title", Title, 1, 200);
        TextRules.Check(errors, nameof(Identifier), "Production identifier", Identifier, 0, 100);
        TextRules.Check(errors, nameof(Location), "Production location", Location, 1, 300);

        var latest = today.AddYears(1);
        if (OriginalDate is not { } date)
        {
            errors.Add(new(nameof(OriginalDate), "Enter the date of original production as YYYY-MM-DD."));
        }
        else if (date < EarliestDate || date > latest)
        {
            errors.Add(new(nameof(OriginalDate),
                $"Date of original production must be from {EarliestDate:yyyy-MM-dd} to {latest:yyyy-MM-dd}."));
        }

        if (Urls.Count > MaxUrls)
        {
            errors.Add(new(nameof(Urls), $"Enter at most {MaxUrls} URLs."));
        }
        else if (Urls.Any(url => !WebUrl.IsValid(url)))
        {
            errors.Add(new(nameof(Urls), "Each URL must be an absolute http or https address of at most 2,000 characters."));
        }

        return errors;
    }
}

/// <summary>When inactive records become due for deletion (REQ-DATA-1).</summary>
public static class Retention
{
    public const int DefaultDays = 365;
    public const int DefaultOriginalImageDays = 30;

    // The first warning is due 30 days ahead, so a shorter period could not give it.
    public const int MinDays = 31;
    public const int MaxDays = 36500;

    public static DateTime DeletionDueUtc(DateTime lastUpdateUtc, int retentionDays) => lastUpdateUtc.AddDays(retentionDays);

    /// <summary>How long before deletion the first warning is due (REQ-DATA-3).</summary>
    public static readonly TimeSpan FirstWarning = TimeSpan.FromDays(30);

    /// <summary>
    /// How long before deletion the final warning is due, and the least time between its delivery and the
    /// deletion (REQ-DATA-4).
    /// </summary>
    public static readonly TimeSpan FinalWarning = TimeSpan.FromDays(7);

    /// <summary>The least time a closed company's files are kept after the closure is confirmed (REQ-DATA-7).</summary>
    public static readonly TimeSpan ClosureMinimum = TimeSpan.FromDays(30);

    /// <summary>When closure files are deleted: the given date, but no sooner than the minimum from now.</summary>
    public static DateTime ClosureFilesUntilUtc(DateTime plannedUtc, DateTime confirmedUtc) =>
        plannedUtc > confirmedUtc + ClosureMinimum ? plannedUtc : confirmedUtc + ClosureMinimum;
}
