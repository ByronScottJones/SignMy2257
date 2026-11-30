using System.Text.RegularExpressions;

namespace SignMy2257.IntegrationTests.Documents;

/// <summary>The project's own files, for tests that keep the documents true.</summary>
internal static class Repository
{
    public static string Root { get; } = FindRoot();

    public static string Read(string path) => File.ReadAllText(Path.Combine(Root, path)).ReplaceLineEndings("\n");

    /// <summary>The text of a section, from its heading to the next heading of the same or a higher level.</summary>
    public static string Section(string document, string heading)
    {
        var level = heading.TakeWhile(c => c == '#').Count();
        var match = Regex.Match(document, $"^{Regex.Escape(heading)}\n(.*?)(?=^#{{1,{level}}} |\\z)",
            RegexOptions.Multiline | RegexOptions.Singleline);
        return match.Success
            ? match.Groups[1].Value
            : throw new InvalidOperationException($"The document has no section \"{heading}\".");
    }

    /// <summary>The rows of the first table in the text, without its heading rows.</summary>
    public static IReadOnlyList<string[]> Table(string text)
    {
        var rows = text.Split('\n').SkipWhile(line => !line.StartsWith('|')).TakeWhile(line => line.StartsWith('|'))
            .Skip(2).Select(line => line.Trim('|').Split(" | ").Select(cell => cell.Trim()).ToArray()).ToList();
        return rows.Count > 0 ? rows : throw new InvalidOperationException("No table was found.");
    }

    /// <summary>The text of each `code span`, which may be wrapped across lines.</summary>
    public static IEnumerable<string> CodeSpans(string text) =>
        Regex.Matches(Regex.Replace(text, "^```.*?^```$", "", RegexOptions.Multiline | RegexOptions.Singleline), "`([^`]+)`")
            .Select(match => Regex.Replace(match.Groups[1].Value, @"\s+", " "));

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "SignMy2257.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName
            ?? throw new InvalidOperationException("Run the tests inside the repository: SignMy2257.slnx was not found.");
    }
}
