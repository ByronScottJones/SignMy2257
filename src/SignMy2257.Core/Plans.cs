using System.Globalization;

namespace SignMy2257.Core;

public enum PlanTier
{
    Free,
    Paid,
}

public enum LimitKind
{
    EmailsPerMonth,
    ActiveProductions,
    PerformersPerProduction,
    MembersPerCompany,
    StorageMiB,
}

/// <summary>Plan limits and the values an administrator may enter. A limit with no value is unlimited.</summary>
public static class Plans
{
    public const long MaxLimit = 1_000_000_000;
    public const int MaxAmountCents = 99_999;
    public const int MaxYearsAhead = 10;
    public const int MaxPaymentText = 100;
    public const long BytesPerMiB = 1024 * 1024;

    public static long? Default(PlanTier tier, LimitKind kind) => kind switch
    {
        LimitKind.EmailsPerMonth => tier == PlanTier.Free ? 20 : 500,
        LimitKind.StorageMiB => tier == PlanTier.Free ? 250 : 10_240,
        _ => null,
    };

    public static string Name(LimitKind kind) => kind switch
    {
        LimitKind.EmailsPerMonth => "Producer-initiated emails per month",
        LimitKind.ActiveProductions => "Active productions",
        LimitKind.PerformersPerProduction => "Performers per production",
        LimitKind.MembersPerCompany => "Members per company",
        LimitKind.StorageMiB => "Stored data in MiB",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>Paid through 23:59:59 UTC of the date, and free afterwards (REQ-PLAN-4).</summary>
    public static PlanTier Tier(DateOnly? paidThrough, DateTime nowUtc) =>
        paidThrough is { } date && DateOnly.FromDateTime(nowUtc) <= date ? PlanTier.Paid : PlanTier.Free;

    /// <summary>A whole number, or nothing for unlimited.</summary>
    public static bool TryParseLimit(string? text, out long? value)
    {
        value = null;
        var trimmed = TextRules.Normalize(text);
        if (trimmed.Length == 0)
        {
            return true;
        }

        if (!long.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number > MaxLimit)
        {
            return false;
        }

        value = number;
        return true;
    }

    /// <summary>US dollars with at most two decimals, as cents, or nothing.</summary>
    public static bool TryParseAmount(string? text, out int? cents)
    {
        cents = null;
        var trimmed = TextRules.Normalize(text);
        if (trimmed.Length == 0)
        {
            return true;
        }

        if (!decimal.TryParse(trimmed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            || amount > MaxAmountCents / 100m || decimal.Round(amount, 2) != amount)
        {
            return false;
        }

        cents = (int)(amount * 100);
        return true;
    }

    /// <summary>A date from today to ten years ahead, both in UTC.</summary>
    public static bool TryParsePaidThrough(string? text, DateOnly today, out DateOnly date) =>
        DateOnly.TryParseExact(TextRules.Normalize(text), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
        && date >= today && date <= today.AddYears(MaxYearsAhead);
}
