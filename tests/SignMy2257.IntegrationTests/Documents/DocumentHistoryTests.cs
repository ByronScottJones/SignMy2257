using System.Globalization;
using System.Text.RegularExpressions;

namespace SignMy2257.IntegrationTests.Documents;

/// <summary>
/// CHANGELOG.md and HANDOFF.md hold no facts that only git knows; tools/changelog-status.sh prints those.
/// </summary>
public class DocumentHistoryTests
{
    private static readonly Regex GitFact = new(
        // A pull request number, a commit id, or the state of a review or merge.
        @"#\d+\b|\bPR\s*\d+\b|/pull/\d+" +
        @"|\b(?=[0-9a-f]*[a-f])(?=[0-9a-f]*\d)(?<![-.])[0-9a-f]{7,40}(?![-.]?[0-9a-f])\b" +
        @"|\bmerged (at|on|in)\b|\bawaiting review\b|\bpending merge\b",
        RegexOptions.IgnoreCase);

    [Theory]
    [InlineData("CHANGELOG.md")]
    [InlineData("HANDOFF.md")]
    public void Holds_no_facts_that_come_from_git(string path) =>
        Repository.Read(path).Split('\n').Where(line => GitFact.IsMatch(line)).Should().BeEmpty();

    [Theory]
    [InlineData("- Outcome: merged as #12")]
    [InlineData("See PR 7 for the review")]
    [InlineData("https://github.com/owner/project/pull/3")]
    [InlineData("- Commits: 83e60e6..917ab00")]
    [InlineData("Fixed in 3aff955.")]
    [InlineData("Merged on 2026-11-30")]
    [InlineData("The branch is awaiting review")]
    public void Such_facts_are_recognized(string line) => GitFact.IsMatch(line).Should().BeTrue();

    [Theory]
    [InlineData("- Written: 2026-11-30T15:22:50Z")]
    [InlineData("Combined waiting invitations; D-66 and REQ-MSG-11 to 13")]
    [InlineData("markdownlint-cli2@0.24.0 and a 1000000 byte limit")]
    [InlineData("Merge the branch, then take the next item")]
    [InlineData("record 550e8400-e29b-41d4-a716-446655440000")]
    public void Ordinary_text_is_allowed(string line) => GitFact.IsMatch(line).Should().BeFalse();

    [Fact]
    public void Every_branch_entry_is_dated_and_newest_comes_first()
    {
        // Entries before the prototype's release heading are this project's, one per unit of work.
        var current = Repository.Read("CHANGELOG.md").Split("\n## [")[0];
        var entries = Regex.Split(current, "^## ", RegexOptions.Multiline).Skip(1).ToList();
        var written = entries.Select(entry => Regex.Match(entry, @"^- Written: (\S+)$", RegexOptions.Multiline)).ToList();

        entries.Should().NotBeEmpty();
        written.Should().OnlyContain(match => match.Success);
        written.Select(match => DateTime.ParseExact(match.Groups[1].Value, "yyyy-MM-dd'T'HH:mm:ss'Z'",
            CultureInfo.InvariantCulture)).Should().BeInDescendingOrder();
    }
}
