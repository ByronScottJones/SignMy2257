using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SignMy2257.Infrastructure.Email;
using SignMy2257.Infrastructure.Notifications;
using SignMy2257.Web;

namespace SignMy2257.IntegrationTests;

/// <summary>A data directory and master key that can outlive one application instance.</summary>
public sealed class TestVolume : IDisposable
{
    public TestVolume()
    {
        Root = Directory.CreateTempSubdirectory("signmy-").FullName;
        DataPath = Path.Combine(Root, "data");
        KeyFile = WriteKey("master.key");
    }

    public string Root { get; }
    public string DataPath { get; }
    public string KeyFile { get; }

    public string WriteKey(string name)
    {
        var path = Path.Combine(Root, name);
        File.WriteAllText(path, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        return path;
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, recursive: true);
        }
    }
}

public sealed class FakeEmailSender : IEmailSender
{
    public ConcurrentQueue<EmailMessage> Sent { get; } = new();
    public bool Fail { get; set; }

    /// <summary>An address whose mail alone is refused.</summary>
    public string? FailTo { get; set; }

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        if (Fail || message.To == FailTo)
        {
            throw new IOException($"Could not reach the server for {message.To}");
        }

        Sent.Enqueue(message);
        return Task.CompletedTask;
    }
}

/// <summary>Collects the notices for administrators instead of sending them.</summary>
public sealed class FakeNotifier : IAdminNotifier
{
    public ConcurrentQueue<AdminNotice> Sent { get; } = new();

    public void Notify(string title, string message) => Sent.Enqueue(new AdminNotice(title, message));
}

/// <summary>The system clock until a test sets a time.</summary>
public sealed class TestClock : TimeProvider
{
    public DateTimeOffset? Now { get; set; }

    public override DateTimeOffset GetUtcNow() => Now ?? base.GetUtcNow();
}

public sealed class CapturedLogs : ILoggerProvider, ILogger
{
    public ConcurrentQueue<string> Lines { get; } = new();
    public ILogger CreateLogger(string categoryName) => this;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Lines.Enqueue(formatter(state, exception) + exception);

    public void Dispose()
    {
    }
}

/// <summary>Gives each request the client address a test has chosen.</summary>
internal sealed class ConnectFrom(Func<IPAddress?> address) : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, step) =>
        {
            if (address() is { } from)
            {
                context.Connection.RemoteIpAddress = from;
            }

            return step(context);
        });
        next(app);
    };
}

/// <summary>The real application, with email captured and background workers removed.</summary>
public sealed class TestApp : WebApplicationFactory<Program>
{
    public const string AdminEmail = "admin@example.com";
    public const string BaseUrl = "https://signmy.example.com";

    private readonly TestVolume _volume;
    private readonly bool _ownsVolume;
    private readonly Dictionary<string, string?> _settings;
    private readonly string _environment;

    public TestApp(TestVolume? volume = null, Dictionary<string, string?>? settings = null, string environment = "Development")
    {
        _ownsVolume = volume is null;
        _volume = volume ?? new TestVolume();
        _settings = settings ?? [];
        _environment = environment;
        ClientOptions.AllowAutoRedirect = false;
        ClientOptions.BaseAddress = new Uri("https://localhost");
    }

    public TestVolume Volume => _volume;
    public FakeEmailSender Email { get; } = new();
    public FakeNotifier Notices { get; } = new();
    public TestClock Clock { get; } = new();
    public CapturedLogs Logs { get; } = new();

    /// <summary>The address requests appear to come from; the test server has none of its own.</summary>
    public IPAddress? From { get; set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var settings = new Dictionary<string, string?>
        {
            ["SignMy2257:DataPath"] = _volume.DataPath,
            ["SignMy2257:MasterKeyFile"] = _volume.KeyFile,
            ["SignMy2257:PublicBaseUrl"] = BaseUrl,
            ["SignMy2257:AdminEmail"] = AdminEmail,
            ["SignMy2257:RateLimitPerMinute"] = "1000",
            ["SignMy2257:Smtp:Host"] = "smtp.example.com",
            ["SignMy2257:Smtp:From"] = "noreply@example.com",
        };
        foreach (var (key, value) in _settings)
        {
            settings[key] = value;
        }

        builder.UseEnvironment(_environment);
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IHostedService>();
            services.RemoveAll<IEmailSender>();
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<IEmailSender>(Email);
            services.RemoveAll<IAdminNotifier>();
            services.AddSingleton<IAdminNotifier>(Notices);
            services.AddSingleton<ILoggerProvider>(Logs);
            services.AddSingleton<IStartupFilter>(new ConnectFrom(() => From));
        });
    }

    /// <summary>A browser that has already accepted storage, unless asked for a first-time visitor.</summary>
    public Browser NewBrowser(bool accepted = true)
    {
        var cookies = new CookieContainer();
        if (accepted)
        {
            cookies.Add(ClientOptions.BaseAddress, new Cookie(StorageConsent.Cookie, StorageConsent.Value));
        }

        return new(CreateDefaultClient(ClientOptions.BaseAddress, new CookieContainerHandler(cookies)));
    }

    /// <summary>Delivers queued email and returns the newest message to an address.</summary>
    public async Task<EmailMessage> LatestEmailAsync(string to)
    {
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OutboxProcessor>().ProcessDueAsync(CancellationToken.None);
        return Email.Sent.Last(m => m.To == to);
    }

    /// <summary>The path and query of the first application link in a message.</summary>
    public static string LinkIn(EmailMessage message) =>
        Regex.Match(message.Body, Regex.Escape(BaseUrl) + @"(\S+)").Groups[1].Value;

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && _ownsVolume)
        {
            _volume.Dispose();
        }
    }
}

/// <summary>Submits the server-rendered forms the way a browser without script does.</summary>
public sealed partial class Browser(HttpClient client)
{
    public const string Password = "correct horse battery";

    public HttpClient Client => client;

    public Task<HttpResponseMessage> GetAsync(string path) => client.GetAsync(path);

    public async Task<HttpResponseMessage> SubmitAsync(string path, string form, Dictionary<string, string> fields)
    {
        var page = await client.GetAsync(path);
        page.StatusCode.Should().Be(HttpStatusCode.OK, "the form at {0} must load", path);
        var token = Token(await page.Content.ReadAsStringAsync());
        var body = new Dictionary<string, string>(fields)
        {
            ["_handler"] = form,
            ["__RequestVerificationToken"] = token,
        };
        return await client.PostAsync(path, new FormUrlEncodedContent(body));
    }

    public async Task<HttpResponseMessage> SubmitFilesAsync(
        string path, string form, Dictionary<string, string> fields, params (string Name, byte[] Content)[] uploads)
    {
        var page = await client.GetAsync(path);
        page.StatusCode.Should().Be(HttpStatusCode.OK, "the form at {0} must load", path);
        using var body = new MultipartFormDataContent
        {
            { new StringContent(form), "_handler" },
            { new StringContent(Token(await page.Content.ReadAsStringAsync())), "__RequestVerificationToken" },
        };
        foreach (var (name, value) in fields)
        {
            body.Add(new StringContent(value), name);
        }

        // The declared type and name are deliberately uninformative: only the content counts.
        foreach (var (name, content) in uploads)
        {
            body.Add(new ByteArrayContent(content), name, "upload.bin");
        }

        return await client.PostAsync(path, body);
    }

    public static string Token(string html) => TokenPattern().Match(html).Groups[1].Value;

    public async Task RegisterAsync(TestApp app, string email)
    {
        var registered = await SubmitAsync("/account/register", "register",
            new() { ["Input.Email"] = email, ["Input.Password"] = Password });
        registered.StatusCode.Should().Be(HttpStatusCode.OK);
        var link = TestApp.LinkIn(await app.LatestEmailAsync(email));
        var confirmed = await SubmitAsync(link, "confirm", []);
        (await confirmed.Content.ReadAsStringAsync()).Should().Contain("Your address is confirmed");
    }

    public Task<HttpResponseMessage> LoginAsync(string email, string password = Password) =>
        SubmitAsync("/account/login", "login", new() { ["Input.Email"] = email, ["Input.Password"] = password });

    public async Task SignUpAsync(TestApp app, string email)
    {
        await RegisterAsync(app, email);
        (await LoginAsync(email)).StatusCode.Should().Be(HttpStatusCode.Found);
    }

    public static Dictionary<string, string> CompanyFields(string name = "Example Studios")
    {
        var fields = new Dictionary<string, string>
        {
            ["Input.LegalName"] = name,
            ["Input.ContactLegalName"] = "Pat Example",
            ["Input.CustodianName"] = "Sam Example",
            ["Input.CustodianTitle"] = "Custodian",
        };
        foreach (var address in new[] { "Address", "CustodianAddress" })
        {
            fields[$"Input.{address}.Line1"] = "742 Distinctive Lane";
            fields[$"Input.{address}.City"] = "Springfield";
            fields[$"Input.{address}.Region"] = "OR";
            fields[$"Input.{address}.PostalCode"] = "97000";
            fields[$"Input.{address}.Country"] = "US";
        }

        return fields;
    }

    /// <summary>Creates a company and returns its identifier.</summary>
    public async Task<string> CreateCompanyAsync(string name = "Example Studios")
    {
        var response = await SubmitAsync("/companies/new", "company", CompanyFields(name));
        response.StatusCode.Should().Be(HttpStatusCode.Found);
        return response.Location().OriginalString.Split('?')[0].Split('/')[^1];
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")]
    private static partial Regex TokenPattern();
}
