using System.Text.RegularExpressions;

namespace SignMy2257.IntegrationTests.Documents;

/// <summary>
/// Each null-forgiving operator says why it is safe, in a comment on its line or the line above
/// (agents/dotnet.md). The search reads text, so it may also flag an exclamation inside a string.
/// </summary>
public class NullForgivingTests
{
    // An exclamation mark that follows a value and does not begin "!=".
    private static readonly Regex Operator = new(@"(?<=[\w)\]>])!(?=[.;,()\[\]{}?: ]|$)");
    private static readonly Regex Explained = new(@"(^|\s)//|@\*");

    private static IEnumerable<int> Unexplained(IReadOnlyList<string> lines) =>
        Enumerable.Range(0, lines.Count).Where(i =>
            Operator.IsMatch(lines[i]) && !Explained.IsMatch(lines[i]) && !(i > 0 && Explained.IsMatch(lines[i - 1])));

    [Fact]
    public void Every_null_forgiving_operator_is_explained()
    {
        var found = new[] { "src", "tests" }
            .SelectMany(folder => Directory.EnumerateFiles(
                Path.Combine(Repository.Root, folder), "*.*", SearchOption.AllDirectories))
            .Where(file => Path.GetExtension(file) is ".cs" or ".razor")
            .Select(file => Path.GetRelativePath(Repository.Root, file))
            // This file holds examples of what it looks for.
            .Where(file => !Regex.IsMatch(file, @"[\\/](bin|obj|Migrations)[\\/]|NullForgivingTests\.cs$"))
            .SelectMany(file =>
            {
                var lines = Repository.Read(file).Split('\n');
                return Unexplained(lines).Select(i => $"{file}:{i + 1}: {lines[i].Trim()}");
            });

        found.Should().BeEmpty();
    }

    [Theory]
    [InlineData("var name = user.Name!;")]
    [InlineData("Find(id)!.Save();")]
    [InlineData("items[0]!, next")]
    [InlineData("public string Name { get; set; } = default!;")]
    [InlineData("<p>@Input!.Email</p>")]
    public void An_unexplained_operator_is_found(string line) => Unexplained([line]).Should().ContainSingle();

    [Theory]
    [InlineData("if (a != b && !c)")]
    [InlineData("return !(await Check());")]
    [InlineData("var name = user.Name!; // Required by the database.")]
    [InlineData("<p>Saved!</p>")]
    public void Other_exclamations_and_explained_ones_pass(string line) => Unexplained([line]).Should().BeEmpty();

    [Fact]
    public void A_comment_above_explains_the_line_below() =>
        Unexplained(["// Signed in, so there is a name.", "var name = user.Name!;"]).Should().BeEmpty();
}
