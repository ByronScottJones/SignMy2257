using System.Net;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Web;

namespace SignMy2257.IntegrationTests;

public sealed class HoneypotTests : IDisposable
{
    private readonly TestApp _app = new();

    public void Dispose() => _app.Dispose();

    public static TheoryData<string> Decoys => [.. Honeypots.Paths];

    private static async Task<(HttpStatusCode Status, string Body, string? Type, bool Cookies)> RefusalAsync(
        Browser browser, HttpMethod method, string path)
    {
        var response = await browser.Client.SendAsync(new HttpRequestMessage(method, path));
        return (response.StatusCode, await response.Content.ReadAsStringAsync(),
            response.Content.Headers.ContentType?.MediaType, response.Headers.Contains("Set-Cookie"));
    }

    [Theory]
    [MemberData(nameof(Decoys))]
    public async Task Decoy_AnyMethod_IsRefusedTheSameWayWithNoCookie(string path)
    {
        var browser = _app.NewBrowser(accepted: false);

        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Post, HttpMethod.Put, HttpMethod.Delete, HttpMethod.Head })
        {
            var (status, body, type, cookies) = await RefusalAsync(browser, method, path);

            status.Should().Be(HttpStatusCode.NotFound, $"{method} {path}");
            cookies.Should().BeFalse();
            if (method != HttpMethod.Head)
            {
                body.Should().Be(Honeypots.Refusal);
                type.Should().Be("text/plain");
            }
        }
    }

    [Theory]
    [InlineData("/WP-Login.php")]
    [InlineData("/wp-admin/setup-config.php")]
    [InlineData("/api/v1/users?id=1")]
    [InlineData("/.git/config")]
    [InlineData("/phpmyadmin/index.php")]
    [InlineData("/.env/")]
    public async Task Decoy_ByCaseOrBeneathIt_IsRefused(string path)
    {
        var (status, body, _, _) = await RefusalAsync(_app.NewBrowser(), HttpMethod.Get, path);

        status.Should().Be(HttpStatusCode.NotFound);
        body.Should().Be(Honeypots.Refusal);
    }

    [Theory]
    [InlineData("/.well-known/security.txt")]
    [InlineData("/administrator")]
    [InlineData("/api-docs")]
    [InlineData("/.environment")]
    [InlineData("/wp-login")]
    public async Task NearMiss_IsAnOrdinaryNotFoundPage(string path)
    {
        var (status, body, _, _) = await RefusalAsync(_app.NewBrowser(), HttpMethod.Get, path);

        status.Should().Be(HttpStatusCode.NotFound);
        body.Should().NotBe(Honeypots.Refusal).And.Contain("<html");
    }

    [Fact]
    public void Decoys_ShadowNoRealRoute()
    {
        var routes = _app.Services.GetServices<EndpointDataSource>().SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(endpoint => "/" + endpoint.RoutePattern.RawText?.Trim('/'))
            .Where(route => !route.StartsWith("/{", StringComparison.Ordinal))
            .ToList();

        routes.Should().NotBeEmpty();
        routes.Where(route => Honeypots.Matches(route)).Should().BeEmpty();
    }

    [Fact]
    public async Task Decoys_AreNeitherLinkedNorListedInRobots()
    {
        var browser = _app.NewBrowser();
        var pages = new[] { "/", "/robots.txt", "/storage", "/account/login", "/account/register" };

        foreach (var page in pages)
        {
            var body = await (await browser.GetAsync(page)).Content.ReadAsStringAsync();

            foreach (var decoy in Honeypots.Paths)
            {
                body.Should().NotContain(decoy, $"{page} must not mention {decoy}");
            }
        }
    }
}
