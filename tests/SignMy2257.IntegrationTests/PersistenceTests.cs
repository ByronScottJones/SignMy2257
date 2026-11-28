using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Infrastructure;
using SignMy2257.Infrastructure.Email;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Storage;
using SignMy2257.Web;

namespace SignMy2257.IntegrationTests;

public sealed class PersistenceTests : IDisposable
{
    private readonly TestVolume _volume = new();

    public void Dispose() => _volume.Dispose();

    [Fact]
    public async Task Data_AfterApplicationIsReplaced_IsStillThere()
    {
        string id;
        using (var first = new TestApp(_volume))
        {
            var owner = first.NewBrowser();
            await owner.SignUpAsync(first, "owner@example.com");
            id = await owner.CreateCompanyAsync();
        }

        using var second = new TestApp(_volume);
        var again = second.NewBrowser();
        (await again.LoginAsync("owner@example.com")).StatusCode.Should().Be(HttpStatusCode.Found);
        (await (await again.GetAsync($"/companies/{id}")).Content.ReadAsStringAsync()).Should().Contain("Distinctive Lane");
    }

    // Startup failures are exercised through AppSetup: the test web host waits forever
    // when the program exits before it has started.
    [Fact]
    public async Task Startup_WithADifferentKey_Fails()
    {
        (await StartAsync()).Dispose();

        var start = () => StartAsync(("SignMy2257:MasterKeyFile", _volume.WriteKey("other.key")));

        await start.Should().ThrowAsync<SetupException>().WithMessage("*does not match*");
    }

    [Fact]
    public async Task Startup_SecondInstanceOnSameData_Fails()
    {
        using var first = await StartAsync();

        var second = () => StartAsync();

        await second.Should().ThrowAsync<SetupException>().WithMessage("*Another instance*");
    }

    [Fact]
    public async Task Startup_DatabaseNewerThanApplication_Fails()
    {
        using (var first = await StartAsync())
        {
            await using var scope = first.App.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.ExecuteSqlRawAsync(
                "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ('99990101000000_Future', '99')");
        }

        var start = () => StartAsync();

        await start.Should().ThrowAsync<SetupException>().WithMessage("*newer*");
    }

    [Theory]
    [InlineData("SignMy2257:PublicBaseUrl", "not a url")]
    [InlineData("SignMy2257:MasterKeyFile", "")]
    [InlineData("SignMy2257:TrustedProxies", "nonsense")]
    [InlineData("SignMy2257:RateLimitPerMinute", "0")]
    [InlineData("SignMy2257:RetentionDays", "30")]
    [InlineData("SignMy2257:RetentionDays", "soon")]
    public async Task Startup_InvalidSetting_FailsAndNamesTheKey(string key, string value)
    {
        var start = () => StartAsync((key, value));

        await start.Should().ThrowAsync<SetupException>().WithMessage($"*{key}*");
    }

    /// <summary>Builds and initializes the application without listening; disposing releases the lock.</summary>
    private async Task<Running> StartAsync(params (string Key, string Value)[] overrides)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development",
            ApplicationName = "signmy2257",
        });
        var settings = new Dictionary<string, string?>
        {
            ["SignMy2257:DataPath"] = _volume.DataPath,
            ["SignMy2257:MasterKeyFile"] = _volume.KeyFile,
            ["SignMy2257:PublicBaseUrl"] = "https://signmy.example.com",
        };
        foreach (var (key, value) in overrides)
        {
            settings[key] = value;
        }

        builder.Configuration.AddInMemoryCollection(settings);
        var app = AppSetup.Build(builder);
        try
        {
            return new Running(app, await AppSetup.InitializeAsync(app));
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    private sealed class Running(WebApplication app, IDisposable instanceLock) : IDisposable
    {
        public WebApplication App => app;

        public void Dispose()
        {
            instanceLock.Dispose();
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    [Fact]
    public void Options_ProductionWithoutSmtpServer_IsInvalid()
    {
        var options = new SignMyOptions { MasterKeyFile = "key", PublicBaseUrl = "https://signmy.example.com" };

        options.Validate(isDevelopment: false).Should().Contain(error => error.Contains("Smtp:Host"));
    }

    [Theory]
    [InlineData("/data", true)]
    [InlineData("/data/inner", true)]
    [InlineData("/database", false)]
    [InlineData("/app", false)]
    public void MountCheck_RecognizesOnlyPathsOnAVolume(string path, bool mounted)
    {
        string[] mountInfo = ["1 0 0:1 / / rw - overlay overlay rw", "2 1 0:2 / /data rw - ext4 /dev/sda rw"];

        DataDirectory.IsOnMountedVolume(mountInfo, path).Should().Be(mounted);
    }

    [Fact]
    public async Task Backup_Daily_CopiesOnceAndKeepsFourteen()
    {
        using var app = new TestApp(_volume);
        app.CreateClient();
        await using var scope = app.Services.CreateAsyncScope();
        var backup = scope.ServiceProvider.GetRequiredService<DatabaseBackup>();
        var daily = Path.Combine(_volume.DataPath, "backups", "daily");
        for (var day = 1; day <= 14; day++)
        {
            Directory.CreateDirectory(Path.Combine(daily, $"200001{day:D2}"));
        }

        backup.RunDaily().Should().BeTrue();
        backup.RunDaily().Should().BeFalse();

        var copies = Directory.GetDirectories(daily).Order().ToList();
        copies.Should().HaveCount(14);
        File.Exists(Path.Combine(copies[^1], "signmy2257.db")).Should().BeTrue();
        File.Exists(Path.Combine(copies[^1], "keys", "keycheck.bin")).Should().BeTrue();
    }

    [Fact]
    public async Task Outbox_Failure_RetriesFiveTimesThenGivesUp()
    {
        using var app = new TestApp(_volume);
        await app.NewBrowser().SubmitAsync("/account/register", "register",
            new() { ["Input.Email"] = "retry@example.com", ["Input.Password"] = Browser.Password });
        app.Email.Fail = true;

        for (var attempt = 1; attempt <= 6; attempt++)
        {
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Outbox.ExecuteUpdateAsync(s => s.SetProperty(m => m.NextAttemptUtc, DateTime.UnixEpoch));
            await scope.ServiceProvider.GetRequiredService<OutboxProcessor>().ProcessDueAsync(default);
            var row = await db.Outbox.AsNoTracking().SingleAsync();
            row.Attempts.Should().Be(attempt);
            (row.FailedUtc is not null).Should().Be(attempt == 6);
        }
    }
}
