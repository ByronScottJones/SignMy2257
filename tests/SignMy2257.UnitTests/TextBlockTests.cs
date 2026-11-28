using FluentAssertions;
using SignMy2257.Core;
using Xunit;

namespace SignMy2257.UnitTests;

public sealed class TextBlockTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("  \r\n \r\n ", "")]
    [InlineData("\n one \r\n\r\n\ttwo\rthree \n\n", "one\n\ntwo\nthree")]
    public void NormalizeBlock_Text_KeepsLinesAndTrimsThem(string? value, string expected) =>
        TextRules.NormalizeBlock(value).Should().Be(expected);

    [Theory]
    [InlineData("a\nbc", 4, null)]
    [InlineData("a\nbc", 3, "at most 3")]
    [InlineData("a\u0007", 10, "not allowed")]
    [InlineData("", 10, null)]
    public void CheckBlock_Text_CountsLineBreaksAndRefusesControlCharacters(string value, int max, string? problem)
    {
        var errors = new List<ValidationError>();

        TextRules.CheckBlock(errors, "Field", "Label", value, max);

        errors.Select(e => e.Message.Contains(problem ?? "?", StringComparison.Ordinal))
            .Should().Equal(problem is null ? [] : new[] { true });
    }
}
