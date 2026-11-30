using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Infrastructure.Email;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace SignMy2257.IntegrationTests;

public sealed class SecurityTests
{
    [Fact]
    public async Task Data_AtRestAndInLogs_HidesAddressesTokensAndPasswords()
    {
        using var app = new TestApp();
        var owner = app.NewBrowser();
        await owner.SignUpAsync(app, "owner@example.com");
        var id = await owner.CreateCompanyAsync();
        await owner.SubmitAsync($"/companies/{id}/members", "invite",
            new() { ["Invite.Email"] = "member@example.com", ["Invite.Role"] = "Member" });
        var token = TestApp.LinkIn(await app.LatestEmailAsync("member@example.com")).Split('/')[^1];
        app.Email.Fail = true;
        await owner.SubmitAsync("/account/forgot-password", "forgot", new() { ["Input.Email"] = "owner@example.com" });
        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<OutboxProcessor>().ProcessDueAsync(default);
        }

        var stored = new StringBuilder();
        // Journals sort after the database they belong to, so they are read first.
        foreach (var file in Directory.EnumerateFiles(app.Volume.DataPath, "*", SearchOption.AllDirectories)
            .OrderByDescending(path => path, StringComparer.Ordinal).ToList())
        {
            if (Path.GetFileName(file) == ".lock")
            {
                continue;
            }

            stored.Append(Encoding.Latin1.GetString(await ReadSharedAsync(file)));
        }

        var data = stored.ToString();
        data.Should().NotContain("Distinctive Lane").And.NotContain(token).And.NotContain(Browser.Password)
            .And.NotContain("<value>", "data protection keys must be encrypted");
        var logs = string.Join('\n', app.Logs.Lines);
        logs.Should().NotContain("owner@example.com").And.NotContain("member@example.com")
            .And.NotContain("Distinctive Lane").And.NotContain(token).And.NotContain(Browser.Password);
    }

    /// <summary>Reads a file SQLite may have open; its brief exclusive locks are waited out.</summary>
    private static async Task<byte[]> ReadSharedAsync(string file)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var copy = new MemoryStream();
                await stream.CopyToAsync(copy);
                return copy.ToArray();
            }
            catch (FileNotFoundException) when (file.EndsWith("-wal", StringComparison.Ordinal) || file.EndsWith("-shm", StringComparison.Ordinal))
            {
                // SQLite removed its journal after folding it into the database, which is also scanned.
                return [];
            }
            catch (IOException) when (attempt < 50)
            {
                await Task.Delay(100);
            }
        }
    }

    [Fact]
    public async Task Changes_AreWrittenToTheAuditLog()
    {
        using var app = new TestApp();
        var owner = app.NewBrowser();
        await owner.SignUpAsync(app, "owner@example.com");
        await owner.CreateCompanyAsync();

        await using var scope = app.Services.CreateAsyncScope();
        var actions = await scope.ServiceProvider.GetRequiredService<AppDbContext>().AuditEvents
            .Select(a => a.Action).ToListAsync();

        actions.Should().Contain("company.created");
    }

    [Fact]
    public async Task Post_WithoutAntiforgeryToken_IsRejected()
    {
        using var app = new TestApp();

        var response = await app.NewBrowser().Client.PostAsync("/account/login",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["_handler"] = "login" }));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Production_PlainHttp_IsRefusedExceptHealth()
    {
        using var app = new TestApp(environment: "Production");
        var client = app.CreateClient(new() { BaseAddress = new Uri("http://localhost"), AllowAutoRedirect = false });

        (await client.GetAsync("/")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync("/health/live")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/health/ready")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Production_Cookies_AreSecureHttpOnlyAndSameSite()
    {
        using var app = new TestApp(environment: "Production");

        var response = await app.NewBrowser().GetAsync("/account/login");

        var cookies = response.Headers.GetValues("Set-Cookie").ToList();
        cookies.Should().NotBeEmpty().And.OnlyContain(c =>
            c.Contains("secure", StringComparison.OrdinalIgnoreCase)
            && c.Contains("httponly", StringComparison.OrdinalIgnoreCase)
            && c.Contains("samesite", StringComparison.OrdinalIgnoreCase));
        response.Headers.Should().Contain(h => h.Key == "Content-Security-Policy");
    }

    [Fact]
    public async Task SensitivePosts_OverTheLimit_AreRateLimitedEvenWithForgedForwardedAddress()
    {
        using var app = new TestApp(settings: new() { ["SignMy2257:RateLimitPerMinute"] = "2" });
        var client = app.CreateClient();
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/account/passkey/request-options");
            request.Headers.Add("X-Forwarded-For", $"203.0.113.{i}");
            statuses.Add((await client.SendAsync(request)).StatusCode);
        }

        statuses[^1].Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task FileStore_RoundTrip_EncryptsAndDetectsTampering()
    {
        using var app = new TestApp();
        var store = app.Services.GetRequiredService<EncryptedFileStore>();
        var content = Encoding.UTF8.GetBytes("synthetic identity image bytes");

        var id = await store.SaveAsync(content, default);

        (await store.ReadAsync(id, default)).Should().Equal(content);
        var bytes = await File.ReadAllBytesAsync(store.PathFor(id));
        Encoding.Latin1.GetString(bytes).Should().NotContain("synthetic");
        var other = Guid.NewGuid();
        // A stored file is always inside a folder.
        Directory.CreateDirectory(Path.GetDirectoryName(store.PathFor(other))!);
        File.Copy(store.PathFor(id), store.PathFor(other));
        await store.Invoking(s => s.ReadAsync(other, default))
            .Should().ThrowAsync<System.Security.Cryptography.CryptographicException>("a moved file must not decrypt");
        bytes[^1] ^= 1;
        await File.WriteAllBytesAsync(store.PathFor(id), bytes);
        await store.Invoking(s => s.ReadAsync(id, default))
            .Should().ThrowAsync<System.Security.Cryptography.CryptographicException>();
    }
}
