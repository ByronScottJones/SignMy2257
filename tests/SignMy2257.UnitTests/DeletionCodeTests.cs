using FluentAssertions;
using SignMy2257.Core;
using Xunit;

namespace SignMy2257.UnitTests;

public sealed class DeletionCodeTests
{
    [Fact]
    public void Create_Often_GivesDifferentSixCharacterCodesFromTheAlphabet()
    {
        var codes = Enumerable.Range(0, 200).Select(_ => DeletionCode.Create()).ToList();

        codes.Should().OnlyContain(code => code.Length == 6 && code.All(c => DeletionCode.Alphabet.Contains(c)));
        codes.Distinct().Count().Should().BeGreaterThan(190);
    }

    [Theory]
    [InlineData("ABC234", true)]
    [InlineData(" abc234 ", true)]
    [InlineData("ABC235", false)]
    [InlineData("ABC23", false)]
    [InlineData("ABC2345", false)]
    [InlineData("ABC 234", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Matches_Entry_IgnoresCaseAndOuterSpaceOnly(string? entry, bool expected) =>
        DeletionCode.Matches("ABC234", entry).Should().Be(expected);

    [Fact]
    public void Matches_EmptyCode_NeverMatches() => DeletionCode.Matches("", "").Should().BeFalse();
}
