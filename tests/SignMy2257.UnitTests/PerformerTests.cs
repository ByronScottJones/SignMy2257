using FluentAssertions;
using SignMy2257.Core;
using Xunit;

namespace SignMy2257.UnitTests;

public sealed class PerformerTests
{
    private static readonly DateOnly Today = new(2026, 11, 27);

    private static PerformerDetails Valid() => new()
    {
        FirstName = "Alex",
        LastName = "Example",
        StageName = "Stage",
        NoOtherNames = true,
        DateOfBirth = new DateOnly(1990, 5, 1),
        Address = new Address { Line1 = "PO Box 4", City = "Springfield", Region = "OR", PostalCode = "97000", Country = "us" },
        IdType = IdType.Passport,
        IdNumber = "X123-45 6",
        IdCountry = "us",
        IdExpiry = new DateOnly(2030, 1, 1),
    };

    private static List<string> Failed(PerformerDetails details, DateOnly? production = null) =>
        details.Normalized().Validate(production ?? Today, Today).Select(e => e.Field).ToList();

    [Fact]
    public void Validate_CompleteDetails_Passes() => Failed(Valid()).Should().BeEmpty();

    [Fact]
    public void Validate_Empty_ReportsEveryRequiredField() =>
        Failed(new PerformerDetails()).Distinct().Should().BeEquivalentTo(
            "FirstName", "LastName", "StageName", "OtherNames", "DateOfBirth",
            "Address.Line1", "Address.City", "Address.Country", "IdType", "IdNumber", "IdCountry", "IdExpiry");

    [Theory]
    [InlineData("2008-12-15", "2026-12-14", "2026-12-20", false)]
    [InlineData("2008-12-15", "2026-12-15", "2026-12-20", true)]
    // Adult by a future production date, but not yet today.
    [InlineData("2008-12-15", "2027-06-01", "2026-11-27", false)]
    // Adult today, but not when the production was made.
    [InlineData("2008-11-01", "2026-10-31", "2026-11-27", false)]
    [InlineData("2008-02-29", "2026-02-28", "2026-11-27", false)]
    [InlineData("2008-02-29", "2026-03-01", "2026-11-27", true)]
    public void Validate_Age_RequiresAnAdultOnBothDates(string born, string production, string today, bool accepted)
    {
        var errors = (Valid() with { DateOfBirth = DateOnly.Parse(born) }).Normalized()
            .Validate(DateOnly.Parse(production), DateOnly.Parse(today));

        errors.Any(e => e.Field == "DateOfBirth").Should().Be(!accepted);
    }

    [Theory]
    [InlineData("1900-01-01")]
    [InlineData("2026-11-28")]
    public void Validate_BirthDateOutOfRange_Fails(string born) =>
        Failed(Valid() with { DateOfBirth = DateOnly.Parse(born) }).Should().Contain("DateOfBirth");

    [Theory]
    [InlineData("2026-11-26", false)]
    [InlineData("2026-11-27", true)]
    public void Validate_IdExpiry_MustCoverTheProductionDate(string expiry, bool accepted) =>
        Failed(Valid() with { IdExpiry = DateOnly.Parse(expiry) }).Contains("IdExpiry").Should().Be(!accepted);

    [Theory]
    [InlineData("A1 2-3", true)]
    [InlineData("A1_23", false)]
    [InlineData("A1/23", false)]
    public void Validate_IdNumber_AllowsLettersDigitsSpacesHyphens(string number, bool accepted) =>
        Failed(Valid() with { IdNumber = number }).Contains("IdNumber").Should().Be(!accepted);

    [Fact]
    public void Validate_NoFirstName_RequiresItToBeEmpty()
    {
        Failed(Valid() with { FirstName = "", NoFirstName = true }).Should().BeEmpty();
        Failed(Valid() with { NoFirstName = true }).Should().Contain("FirstName");
    }

    [Fact]
    public void Validate_OtherNames_NeedNamesOrAnExplicitNone()
    {
        Failed(Valid() with { NoOtherNames = false }).Should().Contain("OtherNames");
        Failed(Valid() with { NoOtherNames = false, OtherNames = ["Former Name"] }).Should().BeEmpty();
        Failed(Valid() with { OtherNames = ["Former Name"] }).Should().Contain("OtherNames");
    }

    [Theory]
    [InlineData(50, true)]
    [InlineData(51, false)]
    public void Validate_OtherNames_EnforcesLimit(int count, bool accepted)
    {
        var names = Enumerable.Range(1, count).Select(i => $"Name {i}").ToList();

        Failed(Valid() with { NoOtherNames = false, OtherNames = names }).Contains("OtherNames").Should().Be(!accepted);
    }

    [Theory]
    [InlineData("Site", "handle", "", true)]
    [InlineData("Site", "handle", "https://example.com/handle", true)]
    [InlineData("Site", "", "", false)]
    [InlineData("Site", "handle", "javascript:alert(1)", false)]
    public void Validate_SocialAccount_ChecksEachPart(string platform, string account, string url, bool accepted) =>
        Failed(Valid() with { SocialAccounts = [new(platform, account, url)] })
            .Contains("SocialAccounts").Should().Be(!accepted);
}
