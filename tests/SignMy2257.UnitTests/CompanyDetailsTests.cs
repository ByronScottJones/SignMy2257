using FluentAssertions;
using SignMy2257.Core;
using Xunit;

namespace SignMy2257.UnitTests;

public class CompanyDetailsTests
{
    private static Address ValidAddress() => new()
    {
        Line1 = "1 Example Street",
        City = "Springfield",
        Region = "OR",
        PostalCode = "97000",
        Country = "US",
    };

    private static CompanyDetails Valid() => new()
    {
        LegalName = "Example Studios LLC",
        ContactLegalName = "Pat Example",
        Address = ValidAddress(),
        CustodianName = "Sam Example",
        CustodianTitle = "Records Custodian",
        CustodianAddress = ValidAddress(),
    };

    [Fact]
    public void Validate_CompleteDetails_ReturnsNoErrors() => Valid().Normalized().Validate().Should().BeEmpty();

    [Fact]
    public void Validate_Empty_ReportsEveryRequiredFieldTogether()
    {
        var fields = new CompanyDetails().Validate().Select(e => e.Field);

        fields.Should().Contain(["LegalName", "ContactLegalName", "Address.Line1", "Address.City", "Address.Country",
            "CustodianName", "CustodianTitle", "CustodianAddress.Line1"]);
    }

    [Theory]
    [InlineData(200, true)]
    [InlineData(201, false)]
    public void Validate_LegalNameLength_EnforcesLimit(int length, bool valid)
    {
        var details = Valid() with { LegalName = new string('a', length) };

        details.Validate().Should().HaveCount(valid ? 0 : 1);
    }

    [Theory]
    [InlineData(0x0007)]
    [InlineData(0xD800)]
    public void Validate_DisallowedCharacters_IsRejected(int codeUnit)
    {
        var name = $"bad{(char)codeUnit}name";
        var details = (Valid() with { LegalName = name }).Normalized();

        details.Validate().Should().ContainSingle(e => e.Field == "LegalName");
    }

    [Fact]
    public void Normalized_TrimsAndComposesUnicode()
    {
        var details = (Valid() with { LegalName = "  Café  " }).Normalized();

        details.LegalName.Should().Be("Café");
    }

    [Theory]
    [InlineData("PO Box 12")]
    [InlineData("P.O. Box 12")]
    [InlineData("Post Office Box 12")]
    [InlineData("Box 12")]
    public void Validate_PostOfficeBox_IsRejected(string line)
    {
        var details = Valid() with { CustodianAddress = ValidAddress() with { Line1 = line } };

        details.Validate().Should().ContainSingle(e => e.Message.Contains("PO box"));
    }

    [Theory]
    [InlineData("12 Boxwood Lane")]
    [InlineData("4 Pobox Road")]
    public void Validate_StreetResemblingBox_IsAccepted(string line)
    {
        var details = Valid() with { Address = ValidAddress() with { Line1 = line } };

        details.Validate().Should().BeEmpty();
    }

    [Theory]
    [InlineData("US", false)]
    [InlineData("CA", false)]
    [InlineData("FR", true)]
    public void Validate_MissingRegionAndPostalCode_DependsOnCountry(string country, bool valid)
    {
        var address = ValidAddress() with { Country = country, Region = "", PostalCode = "" };

        (Valid() with { Address = address }).Validate().Should().HaveCount(valid ? 0 : 2);
    }

    [Theory]
    [InlineData(OrgRole.Owner, true, true)]
    [InlineData(OrgRole.Member, true, false)]
    [InlineData(null, false, false)]
    public void CompanyAccess_Role_GrantsExpectedRights(OrgRole? role, bool view, bool manage)
    {
        CompanyAccess.CanView(role).Should().Be(view);
        CompanyAccess.CanManage(role).Should().Be(manage);
    }
}
