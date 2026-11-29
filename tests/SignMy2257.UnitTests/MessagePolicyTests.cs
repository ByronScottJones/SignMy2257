using System.Globalization;
using FluentAssertions;
using SignMy2257.Core;
using Xunit;

namespace SignMy2257.UnitTests;

public class MessagePolicyTests
{
    [Theory]
    [InlineData("account-confirm")]
    [InlineData("account-reset")]
    [InlineData("account-exists")]
    [InlineData("account-deleted")]
    [InlineData("security-notice")]
    [InlineData("member-invitation")]
    [InlineData("deletion-warning")]
    public void CanOptOut_AccessSecurityAndDeletionMessages_AreAlwaysSent(string kind) =>
        MessagePolicy.CanOptOut(kind).Should().BeFalse();

    [Theory]
    [InlineData("company-suspended")]
    [InlineData("a-kind-added-later")]
    public void CanOptOut_EveryOtherMessage_CanBeRefused(string kind) =>
        MessagePolicy.CanOptOut(kind).Should().BeTrue();

    [Theory]
    [InlineData("  Pat@Example.COM ", "pat@example.com")]
    [InlineData("jose\u0301@example.com", "jos\u00e9@example.com")]
    public void NormalizeAddress_DifferentSpellings_CompareEqual(string entered, string expected) =>
        MessagePolicy.NormalizeAddress(entered).Should().Be(expected);

    [Theory]
    [InlineData("2027-03-01T00:00:00Z", "2027-03-01T00:00:00Z")]
    [InlineData("2027-02-28T23:59:59Z", "2027-02-01T00:00:00Z")]
    [InlineData("2028-12-31T12:00:00Z", "2028-12-01T00:00:00Z")]
    public void MonthStartUtc_AnyMoment_IsTheFirstOfThatMonth(string now, string expected) =>
        MessagePolicy.MonthStartUtc(Utc(now)).Should().Be(Utc(expected));

    [Theory]
    [InlineData("pat@example.com", true)]
    [InlineData("Pat <pat@example.com>", false)]
    [InlineData("pat", false)]
    [InlineData("pat@example.com, sam@example.com", false)]
    public void IsAddress_OnlyOneBareAddress_IsAccepted(string text, bool expected) =>
        MessagePolicy.IsAddress(text).Should().Be(expected);

    [Theory]
    [InlineData("0", true)]
    [InlineData(" 10 ", true)]
    [InlineData("11", false)]
    [InlineData("-1", false)]
    [InlineData("1.5", false)]
    [InlineData(null, false)]
    public void TryParseRecipientLimit_ZeroToTen_IsAccepted(string? text, bool expected) =>
        MessagePolicy.TryParseRecipientLimit(text, out _).Should().Be(expected);

    private static DateTime Utc(string text) =>
        DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
}
