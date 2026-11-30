namespace SignMy2257.IntegrationTests;

/// <summary>A message carried in the address is shown on arrival, not again when a form is posted from there.</summary>
public sealed partial class SubmissionTests
{
    private const string SavedNotice = "<p>Saved.</p>";
    private const string DeletedNotice = "<p>Deleted.</p>";

    [Fact]
    public async Task EmailSettings_RefusedAfterASave_DoNotSayTheyWereSaved()
    {
        var setup = await SubmittedAsync();
        const string Address = "/profile/email?saved=true";

        var arrived = await HtmlAsync(setup.Owner, Address);
        var refused = await PostAsync(setup.Owner, Address, "email-limit", new() { ["Email.Limit"] = "99" });

        arrived.Should().Contain(SavedNotice);
        refused.Should().Contain("whole number from 0 to 10").And.NotContain(SavedNotice);
    }

    [Fact]
    public async Task PlanLimits_RefusedAfterASave_DoNotSayTheyWereSaved()
    {
        var admin = await AdminAsync();
        const string Address = "/admin/plans?saved=true";

        var arrived = await HtmlAsync(admin, Address);
        var refused = await PostAsync(admin, Address, "plan-limits", TierFields(("Paid_StorageMiB", "lots")));

        arrived.Should().Contain(SavedNotice);
        refused.Should().Contain("must be a whole number").And.NotContain(SavedNotice);
    }

    [Fact]
    public async Task Performers_AFormPostedAfterADeletion_DoesNotRepeatTheNotice()
    {
        var setup = await SubmittedAsync();
        var address = $"{setup.Performers}?deleted=true";

        var arrived = await HtmlAsync(setup.Owner, address);
        var refused = await PostAsync(setup.Owner, address, "invite-performer", new() { ["Invite.Label"] = "" });

        arrived.Should().Contain(DeletedNotice);
        refused.Should().NotContain(DeletedNotice);
    }
}
