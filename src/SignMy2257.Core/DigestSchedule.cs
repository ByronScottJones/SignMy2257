using System.Globalization;

namespace SignMy2257.Core;

/// <summary>When a person's combined daily email goes out (REQ-MSG-11).</summary>
public static class DigestSchedule
{
    /// <summary>A time of day as hours and minutes on the 24 hour clock, such as 09:30.</summary>
    public static bool TryParseTime(string? text, out TimeOnly time) =>
        TimeOnly.TryParseExact(TextRules.Normalize(text), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    /// <summary>
    /// The first moment after <paramref name="nowUtc"/> when the clock in the zone shows the time. A time that
    /// a day skips when clocks go forward falls an hour later; a time it repeats counts the first time only.
    /// </summary>
    public static DateTime NextUtc(DateTime nowUtc, TimeOnly time, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone));
        // Yesterday is included because a skipped time can fall past midnight.
        for (var day = today.AddDays(-1); ; day = day.AddDays(1))
        {
            var due = Utc(day.ToDateTime(time, DateTimeKind.Unspecified), zone);
            if (due > nowUtc)
            {
                return due;
            }
        }
    }

    private static DateTime Utc(DateTime local, TimeZoneInfo zone)
    {
        if (zone.IsInvalidTime(local))
        {
            // Read with the offset that applied before the change, which lands as far past it.
            var before = zone.GetUtcOffset(local.AddHours(-3));
            return DateTime.SpecifyKind(local - before, DateTimeKind.Utc);
        }

        var offset = zone.IsAmbiguousTime(local)
            ? zone.GetAmbiguousTimeOffsets(local).Max()
            : zone.GetUtcOffset(local);
        return DateTime.SpecifyKind(local - offset, DateTimeKind.Utc);
    }
}
