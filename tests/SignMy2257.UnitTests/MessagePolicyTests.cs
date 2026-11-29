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
}
