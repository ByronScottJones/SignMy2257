using System.Globalization;
using FluentAssertions;
using SignMy2257.Core;
using Xunit;

namespace SignMy2257.UnitTests;

public sealed class DigestScheduleTests
{
    private static DateTime Utc(string text) =>
        DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);

    [Theory]
    // Later today, and tomorrow once the time has come.
    [InlineData("UTC", "09:00", "2026-03-01T08:59:00Z", "2026-03-01T09:00:00Z")]
    [InlineData("UTC", "09:00", "2026-03-01T09:00:00Z", "2026-03-02T09:00:00Z")]
    // The same local time follows daylight saving.
    [InlineData("America/New_York", "09:00", "2026-01-10T00:00:00Z", "2026-01-10T14:00:00Z")]
    [InlineData("America/New_York", "09:00", "2026-07-10T00:00:00Z", "2026-07-10T13:00:00Z")]
    // A zone ahead of UTC, where the local date is already the next one.
    [InlineData("Asia/Kolkata", "00:15", "2026-03-01T20:00:00Z", "2026-03-02T18:45:00Z")]
    // 02:30 is skipped on 8 March 2026, so it falls at 03:30 local.
    [InlineData("America/New_York", "02:30", "2026-03-08T00:00:00Z", "2026-03-08T07:30:00Z")]
    // 01:30 happens twice on 1 November 2026; only the first counts.
    [InlineData("America/New_York", "01:30", "2026-11-01T00:00:00Z", "2026-11-01T05:30:00Z")]
    [InlineData("America/New_York", "01:30", "2026-11-01T05:30:00Z", "2026-11-02T06:30:00Z")]
    public void NextUtc_ForALocalTime_IsTheNextOccurrence(string zone, string at, string now, string expected)
    {
        DigestSchedule.TryParseTime(at, out var time).Should().BeTrue();

        var next = DigestSchedule.NextUtc(Utc(now), time, TimeZoneInfo.FindSystemTimeZoneById(zone));

        next.Should().Be(Utc(expected));
        next.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Theory]
    [InlineData("00:00", true)]
    [InlineData(" 23:59 ", true)]
    [InlineData("24:00", false)]
    [InlineData("9:00", false)]
    [InlineData("09:00:00", false)]
    [InlineData(null, false)]
    public void TryParseTime_HoursAndMinutes_AreAccepted(string? text, bool expected) =>
        DigestSchedule.TryParseTime(text, out _).Should().Be(expected);
}
