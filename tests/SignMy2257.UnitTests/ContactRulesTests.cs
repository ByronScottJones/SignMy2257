using FluentAssertions;
using SignMy2257.Core;
using Xunit;

namespace SignMy2257.UnitTests;

public sealed class ContactRulesTests
{
    private static IReadOnlyList<ValidationError> Check(ContactKind kind, ContactValue entry) =>
        ContactRules.Validate(kind, ContactRules.Normalize(kind, entry));

    [Theory]
    [InlineData(ContactKind.Email, "name@example.com", true)]
    [InlineData(ContactKind.Email, "  name@example.com  ", true)]
    [InlineData(ContactKind.Email, "name", false)]
    [InlineData(ContactKind.Email, "Name <name@example.com>", false)]
    [InlineData(ContactKind.Email, "", false)]
    [InlineData(ContactKind.Phone, "+1 555-010-0100", true)]
    [InlineData(ContactKind.Phone, "+12345678", true)]
    [InlineData(ContactKind.Phone, "+123456789012345", true)]
    [InlineData(ContactKind.Phone, "+1234567", false)]
    [InlineData(ContactKind.Phone, "+1234567890123456", false)]
    [InlineData(ContactKind.Phone, "15550100100", false)]
    [InlineData(ContactKind.Phone, "+1 (555) 010 0100", false)]
    [InlineData(ContactKind.Phone, "+1555010010x", false)]
    [InlineData(ContactKind.StageName, "A", true)]
    [InlineData(ContactKind.StageName, "   ", false)]
    public void Validate_SingleValue_FollowsTheRules(ContactKind kind, string value, bool valid) =>
        Check(kind, new(value)).Count.Should().Be(valid ? 0 : 1);

    [Theory]
    [InlineData(254, true)]
    [InlineData(255, false)]
    public void Validate_EmailLength_IsLimited(int length, bool valid)
    {
        var address = new string('a', 60) + "@" + new string('b', length - 65) + ".com";

        Check(ContactKind.Email, new(address)).Count.Should().Be(valid ? 0 : 1);
    }

    [Theory]
    [InlineData(ContactKind.StageName, 100, true)]
    [InlineData(ContactKind.StageName, 101, false)]
    public void Validate_StageNameLength_IsLimited(ContactKind kind, int length, bool valid) =>
        Check(kind, new(new string('a', length))).Count.Should().Be(valid ? 0 : 1);

    [Theory]
    [InlineData("Site", "handle", "", null)]
    [InlineData("Site", "handle", "https://example.com/a,b", null)]
    [InlineData("", "handle", "", "Platform")]
    [InlineData("Site", "", "", "Value")]
    [InlineData("Si,te", "handle", "", "Platform")]
    [InlineData("Site", "han,dle", "", "Value")]
    [InlineData("Site", "handle", "example.com", "Url")]
    [InlineData("Site", "handle", "ftp://example.com", "Url")]
    public void Validate_SocialLink_FollowsTheRules(string platform, string account, string url, string? field) =>
        Check(ContactKind.SocialLink, new(account, platform, url)).Select(e => e.Field)
            .Should().Equal(field is null ? [] : new[] { field });

    [Fact]
    public void Normalize_Phone_RemovesSpacesAndHyphensAndOtherKindsKeepThem()
    {
        ContactRules.Normalize(ContactKind.Phone, new(" +1 555-010 0100 ")).Value.Should().Be("+15550100100");
        ContactRules.Normalize(ContactKind.StageName, new(" Jo-Jo Bee ", "x", "y")).Should().Be(new ContactValue("Jo-Jo Bee"));
    }

    [Fact]
    public void IsSame_IgnoresCaseAndWebAddressButNotPlatform()
    {
        ContactRules.IsSame(new("Handle", "Site", "https://a.example"), new("handle", "SITE")).Should().BeTrue();
        ContactRules.IsSame(new("handle", "Site"), new("handle", "Other")).Should().BeFalse();
    }

    [Fact]
    public void WithProfile_FillsAnEmptyStageNameAndListsTheRestAsOtherNames()
    {
        var details = new PerformerDetails { NoOtherNames = true }.WithProfile(["First", "Second"], []);

        details.StageName.Should().Be("First");
        details.OtherNames.Should().Equal("Second");
        details.NoOtherNames.Should().BeFalse();
    }

    [Fact]
    public void WithProfile_KeepsExistingNamesAndPrefersProfileSocialAccounts()
    {
        var saved = new PerformerDetails
        {
            StageName = "Second",
            OtherNames = ["first"],
            SocialAccounts = [new("Old", "old", "")],
        };

        var details = saved.WithProfile(["First", "Second", "Third"], [new("Site", "new", "")]);

        details.StageName.Should().Be("Second");
        details.OtherNames.Should().Equal("first", "Third");
        details.SocialAccounts.Should().Equal(new SocialAccount("Site", "new", ""));
        saved.WithProfile([], []).Should().BeEquivalentTo(saved);
    }
}
