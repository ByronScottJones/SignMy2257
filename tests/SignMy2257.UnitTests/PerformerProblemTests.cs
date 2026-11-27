using FluentAssertions;
using SignMy2257.Core;
using Xunit;

namespace SignMy2257.UnitTests;

public sealed class PerformerProblemTests
{
    private static readonly PerformerDetails Performer = new()
    {
        DateOfBirth = new DateOnly(2000, 6, 15),
        IdExpiry = new DateOnly(2030, 1, 31),
    };

    [Theory]
    [InlineData("2018-06-14", "under 18")]
    [InlineData("2018-06-15", null)]
    [InlineData("2030-01-31", null)]
    [InlineData("2030-02-01", "expired")]
    public void ProblemsFor_ProductionDate_FindsAgeAndExpiry(string date, string? problem)
    {
        var problems = Performer.ProblemsFor(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture));

        if (problem is null)
        {
            problems.Should().BeEmpty();
        }
        else
        {
            problems.Should().ContainSingle().Which.Should().Contain(problem);
        }
    }
}
