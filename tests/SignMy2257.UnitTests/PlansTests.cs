using FluentAssertions;
using SignMy2257.Core;
using Xunit;

namespace SignMy2257.UnitTests;

public sealed class PlansTests
{
    private static readonly DateOnly Today = new(2026, 12, 1);

    [Theory]
    [InlineData(PlanTier.Free, LimitKind.EmailsPerMonth, 20L)]
    [InlineData(PlanTier.Paid, LimitKind.EmailsPerMonth, 500L)]
    [InlineData(PlanTier.Free, LimitKind.ActiveProductions, null)]
    [InlineData(PlanTier.Paid, LimitKind.ActiveProductions, null)]
    [InlineData(PlanTier.Free, LimitKind.PerformersPerProduction, null)]
    [InlineData(PlanTier.Paid, LimitKind.PerformersPerProduction, null)]
    [InlineData(PlanTier.Free, LimitKind.MembersPerCompany, null)]
    [InlineData(PlanTier.Paid, LimitKind.MembersPerCompany, null)]
    [InlineData(PlanTier.Free, LimitKind.StorageMiB, 250L)]
    [InlineData(PlanTier.Paid, LimitKind.StorageMiB, 10_240L)]
    public void Default_EveryTierAndLimit_MatchesTheSpecification(PlanTier tier, LimitKind kind, long? expected) =>
        Plans.Default(tier, kind).Should().Be(expected);

    [Theory]
    [InlineData("2026-12-31T23:59:59Z", PlanTier.Paid)]
    [InlineData("2027-01-01T00:00:00Z", PlanTier.Free)]
    [InlineData("2026-12-01T00:00:00Z", PlanTier.Paid)]
    public void Tier_AroundThePaidThroughDate_EndsAtTheEndOfThatDayUtc(string now, PlanTier expected) =>
        Plans.Tier(new DateOnly(2026, 12, 31), DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture).UtcDateTime)
            .Should().Be(expected);

    [Fact]
    public void Tier_NeverPaidOrRevoked_IsFree() =>
        Plans.Tier(null, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)).Should().Be(PlanTier.Free);

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("  ", null)]
    [InlineData("0", 0L)]
    [InlineData(" 42 ", 42L)]
    [InlineData("1000000000", 1_000_000_000L)]
    public void TryParseLimit_WholeNumberOrEmpty_IsAccepted(string? text, long? expected)
    {
        Plans.TryParseLimit(text, out var value).Should().BeTrue();

        value.Should().Be(expected);
    }

    [Theory]
    [InlineData("1000000001")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("1.5")]
    [InlineData("1,000")]
    [InlineData("1e3")]
    [InlineData("unlimited")]
    [InlineData("99999999999999999999")]
    public void TryParseLimit_AnythingElse_IsRefused(string text) =>
        Plans.TryParseLimit(text, out _).Should().BeFalse();

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("0", 0)]
    [InlineData("12", 1200)]
    [InlineData("12.5", 1250)]
    [InlineData(".05", 5)]
    [InlineData(" 999.99 ", 99_999)]
    [InlineData("999.990", 99_999)]
    public void TryParseAmount_UpToTheMaximum_IsReadAsCents(string? text, int? expected)
    {
        Plans.TryParseAmount(text, out var cents).Should().BeTrue();

        cents.Should().Be(expected);
    }

    [Theory]
    [InlineData("1000")]
    [InlineData("999.991")]
    [InlineData("1.005")]
    [InlineData("-1")]
    [InlineData("1,50")]
    [InlineData("$5")]
    [InlineData("five")]
    public void TryParseAmount_AnythingElse_IsRefused(string text) =>
        Plans.TryParseAmount(text, out _).Should().BeFalse();

    [Theory]
    [InlineData("2026-12-01")]
    [InlineData(" 2027-06-30 ")]
    [InlineData("2036-12-01")]
    public void TryParsePaidThrough_FromTodayToTenYearsAhead_IsAccepted(string text) =>
        Plans.TryParsePaidThrough(text, Today, out _).Should().BeTrue();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2026-11-30")]
    [InlineData("2036-12-02")]
    [InlineData("2027-02-29")]
    [InlineData("12/31/2026")]
    [InlineData("2026-12-1")]
    public void TryParsePaidThrough_AnythingElse_IsRefused(string? text) =>
        Plans.TryParsePaidThrough(text, Today, out _).Should().BeFalse();
}
