using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Core;
using SignMy2257.Infrastructure;
using SignMy2257.Infrastructure.Notifications;
using SignMy2257.Infrastructure.Storage;
using SignMy2257.Web;

namespace SignMy2257.IntegrationTests.Documents;

/// <summary>Fails when text that ENGINEERING.md quotes drifts from the code.</summary>
public class SpecificationTests
{
    private static readonly string Spec = Repository.Read("ENGINEERING.md");

    // Package ids behind each row of the technology table, in the order of the versions in that row.
    private static readonly Dictionary<string, string[]> Packages = new()
    {
        ["Blazor Web App, ASP.NET Core Identity"] = ["Microsoft.AspNetCore.Identity.EntityFrameworkCore"],
        ["Entity Framework Core with SQLite"] = ["Microsoft.EntityFrameworkCore.Sqlite", "Microsoft.EntityFrameworkCore.Design"],
        ["KillerPdf.Engine"] = ["KillerPdf.Engine"],
        ["Microsoft.ML.OnnxRuntime"] = ["Microsoft.ML.OnnxRuntime"],
        ["Magick.NET-Q8-AnyCPU"] = ["Magick.NET-Q8-AnyCPU"],
        ["MailKit"] = ["MailKit"],
        ["QRCoder"] = ["QRCoder"],
        ["xunit, FluentAssertions"] = ["xunit", "FluentAssertions"],
        ["Microsoft.NET.Test.Sdk, xunit.runner.visualstudio, Microsoft.AspNetCore.Mvc.Testing"] =
            ["Microsoft.NET.Test.Sdk", "xunit.runner.visualstudio", "Microsoft.AspNetCore.Mvc.Testing"],
    };

    private static IReadOnlyDictionary<string, string> Technology() =>
        Repository.Table(Repository.Section(Spec, "## 9. Technology and dependencies"))
            .ToDictionary(row => row[0], row => row[1]);

    [Fact]
    public void Every_package_version_matches_the_technology_table()
    {
        var pinned = Regex.Matches(Repository.Read("Directory.Packages.props"), "Include=\"([^\"]+)\" Version=\"([^\"]+)\"")
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
        var table = Technology();

        Packages.Values.SelectMany(ids => ids).Should().BeEquivalentTo(pinned.Keys,
            "each pinned package needs a row in the technology table, listed in this test");
        foreach (var (row, ids) in Packages)
        {
            var versions = table[row].Split(", ");
            for (var i = 0; i < ids.Length; i++)
            {
                // One version may cover every package in its row.
                pinned[ids[i]].Should().Be(versions[versions.Length == 1 ? 0 : i], $"{ids[i]} is listed under \"{row}\"");
            }
        }
    }

    [Fact]
    public void Every_script_tool_version_matches_the_technology_table()
    {
        var table = Technology();
        using var package = JsonDocument.Parse(Repository.Read("package.json"));
        var pinned = package.RootElement.GetProperty("devDependencies").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.GetString());
        const string Row = "Prettier, ESLint, @eslint/js, globals, Vitest, jsdom";
        string[] ids = ["prettier", "eslint", "@eslint/js", "globals", "vitest", "jsdom"];

        ids.Should().BeEquivalentTo(pinned.Keys);
        ids.Select(id => pinned[id]).Should().Equal(table[Row].Split(", "));
    }

    [Fact]
    public void Tool_versions_match_the_files_that_use_them()
    {
        var table = Technology();

        Repository.Read(".github/workflows/ci.yml").Should().Contain($"markdownlint-cli2@{table["markdownlint-cli2"]} ");
        Repository.Read("compose.yaml").Should().Contain($"caddy:{table["Caddy"]}\n");
        Repository.Read("global.json").Should().Contain($"\"{table[".NET and ASP.NET Core"]}.");
        Repository.Read("Directory.Build.props").Should().Contain($"net{table[".NET and ASP.NET Core"]}<");
    }

    [Fact]
    public void Every_build_command_is_run_by_the_workflow()
    {
        var block = Regex.Match(Repository.Section(Spec, "## 10. Build, run, test, and release"), "```bash\n(.*?)```",
            RegexOptions.Singleline).Groups[1].Value;
        var commands = block.Replace("\\\n", " ").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(command => Regex.Replace(command.Trim(), " +", " "));
        var workflow = Repository.Read(".github/workflows/ci.yml");

        foreach (var command in commands)
        {
            // The workflow may add options, so each argument of the documented command must be on one of its lines.
            var words = command.Split(' ');
            workflow.Split('\n').Should().Contain(
                line => words.All(word => $" {line.Trim()} ".Contains($" {word} ", StringComparison.Ordinal)),
                $"the workflow should run \"{command}\"");
        }
    }

    [Fact]
    public void Default_limits_match_the_code()
    {
        var rows = Repository.Table(Repository.Section(Spec, "#### Limits"));
        var kinds = Enum.GetValues<LimitKind>();

        rows.Should().HaveCount(kinds.Length);
        foreach (var (row, kind) in rows.Zip(kinds))
        {
            long? Value(string cell) => cell == "unlimited" ? null : long.Parse(cell, CultureInfo.InvariantCulture);
            (Plans.Default(PlanTier.Free, kind), Plans.Default(PlanTier.Paid, kind)).Should()
                .Be((Value(row[1]), Value(row[2])), row[0]);
        }
    }

    [Fact]
    public void Configuration_keys_and_defaults_match_the_code()
    {
        var rows = Repository.Table(Repository.Section(Spec, "### Configuration"))
            .Where(row => row[0].StartsWith("`SignMy2257__", StringComparison.Ordinal)).ToList();
        var documented = new List<string>();

        foreach (var row in rows)
        {
            var path = row[0].Trim('`').Split("__")[1..];
            documented.Add(string.Join(':', path));
            if (path is ["RateLimitPerMinute"])
            {
                // Read straight from configuration, so its default is in the code that reads it.
                Repository.Read("src/SignMy2257.Web/AppSetup.cs").Should().Contain(path[0]).And.Contain(row[1].Trim('`'));
                continue;
            }

            object target = new SignMyOptions();
            if (path is ["Smtp", _])
            {
                target = new SmtpOptions();
            }
            else if (path is ["Pushover", _])
            {
                target = new PushoverOptions();
            }

            var property = target.GetType().GetProperty(path[^1]);
            property.Should().NotBeNull($"{row[0]} is documented");
            var current = property?.GetValue(target);
            // Settings are written in lower case, as true and false.
            var value = current is bool flag ? (flag ? "true" : "false") : Convert.ToString(current, CultureInfo.InvariantCulture);
            var expected = row[1].StartsWith('`') ? row[1].Split('`')[1] : "";
            (value ?? "").Should().Be(expected, row[0]);
        }

        var settable = typeof(SignMyOptions).GetProperties().Where(p => p.CanWrite && p.PropertyType != typeof(SmtpOptions)
                && p.PropertyType != typeof(PushoverOptions))
            .Select(p => p.Name)
            .Concat(typeof(SmtpOptions).GetProperties().Select(p => $"Smtp:{p.Name}"))
            .Concat(typeof(PushoverOptions).GetProperties().Where(p => p.CanWrite).Select(p => $"Pushover:{p.Name}"));
        settable.Should().BeSubsetOf(documented, "every setting is documented");
    }

    [Fact]
    public async Task Web_routes_match_the_application()
    {
        await using var app = new TestApp();
        using var client = app.CreateClient();
        var routes = app.Services.GetServices<EndpointDataSource>().SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(endpoint => Shape("/" + endpoint.RoutePattern.RawText?.Trim('/')))
            // The framework's own files, and pages reached only when something goes wrong.
            .Where(route => !route.StartsWith("/_", StringComparison.Ordinal) && !route.Contains('.', StringComparison.Ordinal)
                || route.EndsWith(".zip", StringComparison.Ordinal))
            .Except(["/error", "/not-found", "/{}"])
            .Distinct().ToList();
        var documented = Repository.Table(Repository.Section(Spec, "### Web routes"))
            .SelectMany(row => Repository.CodeSpans(row[0])).Select(Shape).ToList();

        foreach (var route in routes)
        {
            documented.Should().Contain(
                pattern => Covers(pattern, route),
                $"the route {route} should be in the web routes table");
        }

        documented.Where(pattern => !pattern.EndsWith("/*", StringComparison.Ordinal)).Should()
            .BeSubsetOf(routes, "each documented route should exist");
    }

    [Fact]
    public void Decoy_paths_match_the_application()
    {
        var documented = Repository.Table(Repository.Section(Spec, "### Decoy paths"))
            .SelectMany(row => Repository.CodeSpans(row[0])).ToList();

        documented.Should().BeEquivalentTo(Honeypots.Paths);
        Spec.Should().Contain($"`{Honeypots.Refusal}`", "the refusal body is quoted in REQ-SEC-9");
    }

    [Fact]
    public void Honeypot_log_line_and_location_match_the_application()
    {
        var section = Repository.Section(Spec, "### Honeypot log");
        var line = HoneypotLog.Line(
            new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero), System.Net.IPAddress.Parse("203.0.113.5"), "GET", "/wp-login.php");

        section.Should().Contain(line, "the worked example is the line the code writes");
        Spec.Should().Contain("logs/honeypot.log");
        new DataDirectory("/data").Logs.Should().Be("/data/logs", "the layout lists logs/ beneath the data directory");
    }

    [Fact]
    public void Quoted_messages_are_in_the_code()
    {
        var source = Regex.Replace(string.Join('\n',
                Directory.EnumerateFiles(Path.Combine(Repository.Root, "src"), "*.*", SearchOption.AllDirectories)
                    .Where(file => Path.GetExtension(file) is ".cs" or ".razor" or ".js")
                    .Where(file => !Regex.IsMatch(file, @"[\\/](bin|obj|Migrations)[\\/]"))
                    .Select(File.ReadAllText)),
            // Join strings written in pieces, drop escapes, and treat any run of space as one.
            "\"\\s*\\+\\s*\\$?\"", "").Replace("\\\"", "\"");
        source = Regex.Replace(source, @"\s+", " ");
        // A quoted message is a code span of several words that ends as a sentence does.
        var messages = Repository.CodeSpans(Spec).Where(span => Regex.IsMatch(span, @"^[A-Z{].* .*[.:]$")).ToList();

        messages.Should().HaveCountGreaterThan(10, "the specification quotes the messages people see");
        var missing = messages.Where(message =>
            // Names and numbers stand for values filled in at run time, and a limit's name is passed in.
            !Regex.Split(message, @"\{[A-Za-z]+\}|\d+(?:\.\d+)?|(?<=\.) |(?= reached \()").Where(part => part.Trim().Length > 2)
                .All(part => source.Contains(part.Trim(), StringComparison.Ordinal)));
        missing.Should().BeEmpty();
    }

    [Fact]
    public void Age_example_is_true()
    {
        var example = Regex.Match(Spec,
            @"A person born (\S+) is rejected for a\s+production dated (\S+) and accepted for (\d{4}-\d{2}-\d{2})");
        example.Success.Should().BeTrue();
        DateOnly Date(int group) => DateOnly.ParseExact(example.Groups[group].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var person = new PerformerDetails { DateOfBirth = Date(1) };

        person.ProblemsFor(Date(2)).Should().ContainSingle();
        person.ProblemsFor(Date(3)).Should().BeEmpty();
    }

    [Fact]
    public void Retention_example_is_true()
    {
        var example = Repository.Section(Spec, "#### Retention example");
        var times = Regex.Matches(example, @"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z")
            .Select(m => DateTime.Parse(m.Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal)).ToList();
        var dates = Regex.Matches(example, @"\d{4}-\d{2}-\d{2}(?!T)")
            .Select(m => DateOnly.ParseExact(m.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture)).ToList();

        times.Should().HaveCount(2);
        Retention.DeletionDueUtc(times[0], Retention.DefaultDays).Should().Be(times[1]);
        // The final warning's acceptance, and the earliest deletion after it.
        dates[1].Should().Be(dates[0].AddDays(Retention.FinalWarning.Days));
    }

    private static bool Covers(string pattern, string route) =>
        pattern.EndsWith("/*", StringComparison.Ordinal)
            ? (route + "/").StartsWith(pattern[..^1], StringComparison.Ordinal)
            : route == pattern;

    // Routes are compared without parameter names or constraints.
    private static string Shape(string route) => Regex.Replace(route, @"\{[^{}]*\}", "{}");
}
