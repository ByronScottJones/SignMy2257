using System.Text.Json;
using SignMy2257.Web;

namespace SignMy2257.IntegrationTests;

public sealed class CommandLineTests
{
    [Theory]
    [InlineData("-h")]
    [InlineData("-H")]
    [InlineData("--help")]
    [InlineData("--HELP")]
    [InlineData("-?")]
    public void Parse_HelpSpellings_PrintHelpAndExitZero(string argument)
    {
        var result = CommandLine.Parse([argument]);

        result.ExitCode.Should().Be(0);
        result.Output.Should().Contain("Usage:").And.Contain("Exit codes:");
    }

    [Theory]
    [InlineData("-V")]
    [InlineData("--version")]
    public void Parse_Version_PrintsOneLine(string argument) =>
        CommandLine.Parse([argument]).Output.Should().MatchRegex(@"^signmy2257 \d+\.\d+\.\d+$");

    [Fact]
    public void Parse_AboutWithMissingConfig_StillSucceeds()
    {
        var json = CommandLine.Parse(["--config=/does/not/exist", "--about", "--format=json"]);
        var yaml = CommandLine.Parse(["--about"]);

        json.ExitCode.Should().Be(0);
        var root = JsonDocument.Parse(json.Output).RootElement;
        foreach (var property in root.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String))
        {
            yaml.Output.Should().Contain($"{property.Name}: \"{property.Value.GetString()}\"");
        }

        foreach (var property in root.GetProperty("build").EnumerateObject())
        {
            yaml.Output.Should().Contain($"  {property.Name}: \"{property.Value.GetString()}\"");
        }
    }

    [Theory]
    [InlineData("--restore-company")]
    [InlineData("--restore-company=not-an-id")]
    [InlineData("--list-closures --restore-company=2f1c1a52-9d0e-4a7a-9c57-0a4a1f5f7a11")]
    public void Parse_BadMaintenanceArguments_ExitTwo(string arguments) =>
        CommandLine.Parse(arguments.Split(' ')).ExitCode.Should().Be(2);

    [Theory]
    [InlineData("--nonsense")]
    [InlineData("--format=xml")]
    [InlineData("--format=json")]
    [InlineData("--config")]
    [InlineData("stray")]
    public void Parse_InvalidArguments_ExitTwoWithAnError(string argument)
    {
        var result = CommandLine.Parse([argument]);

        result.ExitCode.Should().Be(2);
        result.Error.Should().NotBeEmpty();
    }

    [Theory]
    [InlineData("-c", "file.json")]
    [InlineData("--config", "file.json")]
    [InlineData("--config=file.json", null)]
    [InlineData("-cfile.json", null)]
    public void Parse_ConfigForms_AreAccepted(string first, string? second)
    {
        var result = CommandLine.Parse(second is null ? [first] : [first, second]);

        result.ExitCode.Should().BeNull();
        result.ConfigPath.Should().Be("file.json");
    }
}
