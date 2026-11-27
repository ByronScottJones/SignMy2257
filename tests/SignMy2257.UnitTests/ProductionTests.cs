using FluentAssertions;
using SignMy2257.Core;
using Xunit;

namespace SignMy2257.UnitTests;

public sealed class ProductionTests
{
    private static readonly DateOnly Today = new(2026, 11, 27);

    private static ProductionDetails Valid() => new()
    {
        Title = "Example Title",
        OriginalDate = Today,
        Location = "Springfield",
    };

    private static IEnumerable<string> Failed(ProductionDetails details) =>
        details.Normalized().Validate(Today).Select(e => e.Field);

    [Fact]
    public void Validate_RequiredFieldsOnly_Passes() => Failed(Valid()).Should().BeEmpty();

    [Fact]
    public void Validate_Empty_ReportsEveryRequiredField() =>
        Failed(new ProductionDetails()).Should().BeEquivalentTo("Title", "OriginalDate", "Location");

    [Theory]
    [InlineData("1989-12-31", false)]
    [InlineData("1990-01-01", true)]
    [InlineData("2027-11-27", true)]
    [InlineData("2027-11-28", false)]
    public void Validate_OriginalDate_EnforcesRange(string date, bool accepted) =>
        Failed(Valid() with { OriginalDate = DateOnly.Parse(date) }).Contains("OriginalDate").Should().Be(!accepted);

    [Theory]
    [InlineData("https://example.com/title", true)]
    [InlineData("http://example.com", true)]
    [InlineData("ftp://example.com", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("/relative", false)]
    [InlineData("example.com", false)]
    public void Validate_Url_AcceptsOnlyAbsoluteWebAddresses(string url, bool accepted) =>
        Failed(Valid() with { Urls = [url] }).Contains("Urls").Should().Be(!accepted);

    [Theory]
    [InlineData(50, true)]
    [InlineData(51, false)]
    public void Validate_UrlCount_EnforcesLimit(int count, bool accepted)
    {
        var urls = Enumerable.Range(1, count).Select(i => $"https://example.com/{i}").ToList();

        Failed(Valid() with { Urls = urls }).Contains("Urls").Should().Be(!accepted);
    }

    [Fact]
    public void Normalized_BlankUrlLines_AreDropped() =>
        (Valid() with { Urls = ["  ", " https://example.com ", ""] }).Normalized().Urls
            .Should().Equal("https://example.com");

    [Fact]
    public void DeletionDue_DefaultPeriod_MatchesTheSpecificationExample() =>
        Retention.DeletionDueUtc(new DateTime(2027, 3, 1, 10, 0, 0, DateTimeKind.Utc), Retention.DefaultDays)
            .Should().Be(new DateTime(2028, 2, 29, 10, 0, 0, DateTimeKind.Utc));
}
