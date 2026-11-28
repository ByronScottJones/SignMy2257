using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SignMy2257.Web;

/// <summary>The parsed standard arguments (ENGINEERING.md section 3).</summary>
public sealed record CommandLine(
    int? ExitCode, string Output, string Error, string? ConfigPath, IReadOnlyList<string> HostArguments)
{
    /// <summary>Set to list the closed companies and exit.</summary>
    public bool ListClosures { get; init; }

    /// <summary>Set to restore this closed company and exit.</summary>
    public Guid? RestoreCompany { get; init; }

    private const string Usage = "Run 'signmy2257 --help' for usage.";

    // Arguments consumed by the ASP.NET Core host and by the integration test host.
    private static readonly string[] HostOptions = ["--environment", "--contentRoot", "--applicationName", "--urls"];

    public static string Help { get; } = """
        signmy2257 - collect performer records and generate 18 U.S.C. § 2257 forms

        Usage:
          signmy2257 [options]

        Options:
          -h, -H, --help, --HELP, -?   Show this help and exit
          -V, --version                Print the version and exit
          --about                      Print identity and build metadata and exit
          --format=<text|yaml|json>    Format for --about (default: yaml)
          -c <path>, --config=<path>   Settings file used instead of appsettings.json
          --urls=<url>                 Address to listen on
          --environment=<name>         Development or Production (default: Production)
          --list-closures              List closed companies and exit
          --restore-company=<id>       Restore a closed company and exit; stop the server first
          --SignMy2257:<Key>=<value>   Override one setting

        Environment variables:
          ASPNETCORE_HTTP_PORTS              Listening port (default: 8080 in the container)
          SignMy2257__DataPath               Data directory (default: /data; ./Data in development)
          SignMy2257__MasterKeyFile          Required. File with 32 random bytes in Base64
          SignMy2257__PublicBaseUrl          Required. Absolute HTTPS URL used in links
          SignMy2257__AdminEmail             Account that receives the administrator role
          SignMy2257__TrustedProxies         Comma-separated addresses or CIDR ranges
          SignMy2257__RateLimitPerMinute     Sensitive requests per client per minute (default: 20)
          SignMy2257__Smtp__Host             Required in production
          SignMy2257__Smtp__Port             Default: 587
          SignMy2257__Smtp__Security         StartTls (default) or Tls
          SignMy2257__Smtp__Username         Optional
          SignMy2257__Smtp__PasswordFile     Required with a username
          SignMy2257__Smtp__From             Required in production

        Configuration files:
          appsettings.json, appsettings.<environment>.json

        Exit codes:
          0 success, 1 failure, 2 invalid arguments, 128+signal when terminated

        Example:
          signmy2257 --config=/etc/signmy2257/appsettings.json
        """;

    public static CommandLine Parse(IReadOnlyList<string> args)
    {
        bool help = false, version = false, about = false, listClosures = false;
        Guid? restore = null;
        string? format = null, config = null;
        var host = new List<string>();

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            var equals = arg.IndexOf('=');
            var name = equals > 0 ? arg[..equals] : arg;
            var inline = equals > 0 ? arg[(equals + 1)..] : null;

            // Takes the value from "--name=value" or from the following argument.
            string? Value() => inline ?? (i + 1 < args.Count ? args[++i] : null);

            if (arg is "-h" or "-H" or "--help" or "--HELP" or "-?")
            {
                help = true;
            }
            else if (arg is "-V" or "--version")
            {
                version = true;
            }
            else if (arg is "--about")
            {
                about = true;
            }
            else if (arg is "--list-closures")
            {
                listClosures = true;
            }
            else if (name == "--restore-company")
            {
                if (!Guid.TryParse(Value(), out var company))
                {
                    return Invalid("--restore-company needs a company identifier.");
                }

                restore = company;
            }
            else if (name == "--format")
            {
                format = Value();
                if (format is not ("text" or "yaml" or "json"))
                {
                    return Invalid("--format must be text, yaml, or json.");
                }
            }
            else if (name is "-c" or "--config" || (arg.StartsWith("-c", StringComparison.Ordinal) && !arg.StartsWith("--", StringComparison.Ordinal) && arg.Length > 2))
            {
                config = name is "-c" or "--config" ? Value() : arg[2..];
                if (string.IsNullOrEmpty(config))
                {
                    return Invalid("--config needs a path.");
                }
            }
            else if (HostOptions.Contains(name, StringComparer.OrdinalIgnoreCase)
                || name.Equals("--SignMy2257", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("--SignMy2257:", StringComparison.OrdinalIgnoreCase))
            {
                var value = Value();
                if (value is null)
                {
                    return Invalid($"{name} needs a value.");
                }

                host.Add($"{name}={value}");
            }
            else
            {
                return Invalid($"Unknown argument '{name}'.");
            }
        }

        if (help)
        {
            return Exit(Help);
        }

        if (version)
        {
            return Exit($"signmy2257 {Version}");
        }

        if (about)
        {
            return Exit(About(format == "json"));
        }

        if (listClosures && restore is not null)
        {
            return Invalid("Use --list-closures or --restore-company, not both.");
        }

        return format is null
            ? new CommandLine(null, string.Empty, string.Empty, config, host)
            {
                ListClosures = listClosures,
                RestoreCompany = restore,
            }
            : Invalid("--format applies only to --about.");

        CommandLine Exit(string output) => new(0, output, string.Empty, null, []);
        static CommandLine Invalid(string message) => new(2, string.Empty, $"{message}\n{Usage}", null, []);
    }

    private static Assembly App => typeof(CommandLine).Assembly;

    private static string Informational =>
        App.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    public static string Version => Informational.Split('+')[0];

    private static string? Metadata(string key) =>
        App.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value;

    private static string About(bool json)
    {
        var commit = Informational.Split('+') is [_, var hash] ? hash[..Math.Min(7, hash.Length)] : null;
        var about = new AboutData(
            "signmy2257",
            Version,
            "Collects performer records and generates 18 U.S.C. § 2257 forms.",
            "https://github.com/ByronScottJones/SignMy2257",
            "MIT",
            ["Byron Scott Jones"],
            "Byron Scott Jones",
            "https://github.com/ByronScottJones/SignMy2257/issues",
            new BuildData(
                Metadata("BuildTarget") ?? "unknown",
                commit,
                Metadata("BuildTimestamp") ?? "unknown",
                Metadata("BuildCompiler") ?? "unknown",
                Metadata("BuildProfile")?.ToLowerInvariant()));

        if (json)
        {
            return JsonSerializer.Serialize(about, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                WriteIndented = true,
            });
        }

        // Every value is quoted, so none can be read as a number, boolean, or mapping.
        static string Q(string value) => $"\"{value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
        var lines = new List<string>
        {
            $"name: {Q(about.Name)}", $"version: {Q(about.Version)}", $"purpose: {Q(about.Purpose)}",
            $"repository: {Q(about.Repository)}", $"license: {Q(about.License)}", "authors:",
        };
        lines.AddRange(about.Authors.Select(a => $"  - {Q(a)}"));
        lines.AddRange([$"owner: {Q(about.Owner)}", $"support: {Q(about.Support)}", "build:", $"  target: {Q(about.Build.Target)}"]);
        if (about.Build.Commit is not null)
        {
            lines.Add($"  commit: {Q(about.Build.Commit)}");
        }

        lines.AddRange([$"  timestamp: {Q(about.Build.Timestamp)}", $"  compiler: {Q(about.Build.Compiler)}"]);
        if (about.Build.Profile is not null)
        {
            lines.Add($"  profile: {Q(about.Build.Profile)}");
        }

        return string.Join('\n', lines);
    }

    private sealed record AboutData(
        string Name, string Version, string Purpose, string Repository, string License,
        string[] Authors, string Owner, string Support, BuildData Build);

    private sealed record BuildData(string Target, string? Commit, string Timestamp, string Compiler, string? Profile);
}
