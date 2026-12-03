using System.Net;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Web;

namespace SignMy2257.IntegrationTests;

public sealed class HoneypotLogTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    private static HttpClient ClientFrom(TestApp app, string address)
    {
        app.From = IPAddress.Parse(address);
        return app.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
    }

    private static string[] LinesIn(TestApp app) =>
        File.Exists(app.Services.GetRequiredService<HoneypotLog>().File)
            ? File.ReadAllLines(app.Services.GetRequiredService<HoneypotLog>().File)
            : [];

    [Fact]
    public async Task Hit_AddsOneLineWithTheTimeTheAddressTheMethodAndThePath()
    {
        using var app = new TestApp();
        app.Clock.Now = Noon;
        var client = ClientFrom(app, "203.0.113.5");

        await client.GetAsync("/wp-login.php?user=a&token=secret");
        await client.PostAsync("/.env", null);

        LinesIn(app).Should().Equal(
            "2026-12-03T12:00:00Z honeypot 203.0.113.5 GET /wp-login.php",
            "2026-12-03T12:00:00Z honeypot 203.0.113.5 POST /.env");
    }

    [Fact]
    public async Task Hit_BehindATrustedProxy_LogsTheForwardedClientNotTheProxy()
    {
        using var app = new TestApp(settings: new() { ["SignMy2257:TrustedProxies"] = "10.0.0.0/8" });
        app.Clock.Now = Noon;
        var client = ClientFrom(app, "10.1.2.3");
        using var request = new HttpRequestMessage(HttpMethod.Get, "/wp-login.php");
        request.Headers.Add("X-Forwarded-For", "198.51.100.7");

        await client.SendAsync(request);

        LinesIn(app).Should().ContainSingle().Which.Should().Contain(" 198.51.100.7 ").And.NotContain("10.1.2.3");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("10.0.0.0/8")]
    public async Task Hit_FromAnUntrustedSender_IgnoresAForgedForwardedAddress(string? proxies)
    {
        using var app = new TestApp(settings: new() { ["SignMy2257:TrustedProxies"] = proxies });
        app.Clock.Now = Noon;
        var client = ClientFrom(app, "192.0.2.44");
        using var request = new HttpRequestMessage(HttpMethod.Get, "/wp-login.php");
        request.Headers.Add("X-Forwarded-For", "198.51.100.7");

        await client.SendAsync(request);

        LinesIn(app).Should().ContainSingle().Which.Should().Contain(" 192.0.2.44 ").And.NotContain("198.51.100.7");
    }

    [Theory]
    [InlineData("/.git/%0Aevil%20line", "/.git/?evil?line")]
    [InlineData("/api/%E2%80%A8x", "/api/?x")]
    public async Task Hit_WithControlCharactersInThePath_IsStillOneLine(string sent, string logged)
    {
        using var app = new TestApp();
        app.Clock.Now = Noon;

        await ClientFrom(app, "203.0.113.5").GetAsync(sent);

        File.ReadAllText(app.Services.GetRequiredService<HoneypotLog>().File).Should()
            .Be($"2026-12-03T12:00:00Z honeypot 203.0.113.5 GET {logged}\n");
    }

    [Fact]
    public void Line_ForAMappedAddressALongPathAndAnOddMethod_IsPlainAndShort()
    {
        var line = HoneypotLog.Line(Noon, IPAddress.Parse("::ffff:203.0.113.5"), "BREW", "/api/" + new string('a', 500));

        line.Should().StartWith("2026-12-03T12:00:00Z honeypot 203.0.113.5 OTHER /api/aaa");
        line.Length.Should().BeLessThan(160);
        HoneypotLog.Line(Noon, null, "get", "/.env").Should().Be("2026-12-03T12:00:00Z honeypot unknown GET /.env");
    }

    [Fact]
    public async Task Hit_AfterTheFileWasMovedAway_StartsANewFile()
    {
        using var app = new TestApp();
        var client = ClientFrom(app, "203.0.113.5");
        var log = app.Services.GetRequiredService<HoneypotLog>().File;
        await client.GetAsync("/.env");

        File.Move(log, log + ".1");
        await client.GetAsync("/.env");

        File.ReadAllLines(log).Should().ContainSingle();
        File.ReadAllLines(log + ".1").Should().ContainSingle();
    }

    [Fact]
    public async Task Hit_WhenTheLogCannotBeWritten_IsStillRefusedAndTheFailureIsReportedWithoutTheLine()
    {
        using var app = new TestApp();
        var client = ClientFrom(app, "203.0.113.5");
        Directory.CreateDirectory(app.Services.GetRequiredService<HoneypotLog>().File);

        var response = await client.GetAsync("/wp-login.php");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync()).Should().Be(Honeypots.Refusal);
        app.Logs.Lines.Should().Contain(line => line.Contains("honeypot log could not be written"))
            .And.NotContain(line => line.Contains("203.0.113.5") || line.Contains("wp-login"));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/administrator")]
    [InlineData("/account/login")]
    [InlineData("/nothing-here")]
    public async Task OrdinaryRequests_AddNothing(string path)
    {
        using var app = new TestApp();

        await ClientFrom(app, "203.0.113.5").GetAsync(path);

        LinesIn(app).Should().BeEmpty();
    }
}
