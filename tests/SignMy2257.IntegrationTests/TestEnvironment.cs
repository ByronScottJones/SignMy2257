using System.Runtime.CompilerServices;

namespace SignMy2257.IntegrationTests;

internal static class TestEnvironment
{
    // Tests never edit settings while running, and file watching hangs in some sandboxes.
    [ModuleInitializer]
    internal static void DisableConfigurationReload() =>
        Environment.SetEnvironmentVariable("DOTNET_hostBuilder__reloadConfigOnChange", "false");
}
