using Microsoft.Extensions.Configuration.Json;
using SignMy2257.Infrastructure;
using SignMy2257.Web;

var command = CommandLine.Parse(args);
if (command.ExitCode is { } exitCode)
{
    if (command.Output.Length > 0)
    {
        Console.Out.WriteLine(command.Output);
    }

    if (command.Error.Length > 0)
    {
        Console.Error.WriteLine(command.Error);
    }

    return exitCode;
}

try
{
    var builder = WebApplication.CreateBuilder(command.HostArguments.ToArray());
    if (command.ConfigPath is not null)
    {
        UseConfigFile(builder.Configuration, command.ConfigPath);
    }

    await using var app = AppSetup.Build(builder);
    using var instanceLock = await AppSetup.InitializeAsync(app);
    if (command.ListClosures || command.RestoreCompany is not null)
    {
        return await Maintenance.RunAsync(app.Services, command, Console.Out, Console.Error);
    }

    await app.RunAsync();
    return 0;
}
catch (SetupException ex)
{
    Console.Error.WriteLine($"signmy2257: {ex.Message}");
    return 1;
}

// The named file takes the place of appsettings.json and its environment variant.
static void UseConfigFile(ConfigurationManager configuration, string path)
{
    var full = Path.GetFullPath(path);
    if (!File.Exists(full))
    {
        throw new SetupException("The file named by --config does not exist.");
    }

    var sources = ((IConfigurationBuilder)configuration).Sources;
    var defaults = sources.OfType<JsonConfigurationSource>()
        .Where(s => s.Path?.StartsWith("appsettings", StringComparison.OrdinalIgnoreCase) == true)
        .ToList();
    var index = defaults.Count > 0 ? sources.IndexOf(defaults[0]) : 0;
    foreach (var source in defaults)
    {
        sources.Remove(source);
    }

    var replacement = new JsonConfigurationSource { Path = full, Optional = false };
    replacement.ResolveFileProvider();
    try
    {
        sources.Insert(index, replacement);
    }
    catch (Exception ex) when (ex is InvalidDataException or IOException or FormatException)
    {
        throw new SetupException("The file named by --config is not valid JSON settings.", ex);
    }
}

public partial class Program;
