using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace SignMy2257.IntegrationTests;

public sealed partial class ThemeTests : IDisposable
{
    private readonly TestApp _app = new();

    public void Dispose() => _app.Dispose();

    private static async Task<string> HtmlAsync(Browser browser, string path) =>
        await (await browser.GetAsync(path)).Content.ReadAsStringAsync();

    [Fact]
    public async Task Theme_NoChoice_FollowsTheSystem()
    {
        var html = await HtmlAsync(_app.NewBrowser(), "/");

        html.Should().Contain("<html lang=\"en\">").And.Contain("Sign My 2257");
    }

    [Fact]
    public async Task Theme_Chosen_IsRememberedAndCanReturnToTheSystem()
    {
        var browser = _app.NewBrowser();

        var chosen = await ChooseAsync(browser, "dark", "/account/login");

        chosen.StatusCode.Should().Be(HttpStatusCode.Found);
        chosen.Headers.Location!.OriginalString.Should().Be("/account/login");
        (await HtmlAsync(browser, "/")).Should().Contain("data-theme=\"dark\"");

        await ChooseAsync(browser, "system", "/");

        (await HtmlAsync(browser, "/")).Should().Contain("<html lang=\"en\">");
    }

    [Theory]
    [InlineData("https://evil.example.com/")]
    [InlineData("//evil.example.com")]
    [InlineData("/\\evil.example.com")]
    public async Task Theme_ReturnAddressElsewhere_IsNotFollowed(string address)
    {
        var response = await ChooseAsync(_app.NewBrowser(), "light", address);

        response.Headers.Location!.OriginalString.Should().Be("/");
    }

    [Fact]
    public async Task Theme_WithoutAntiforgeryToken_IsRefused()
    {
        var response = await _app.NewBrowser().Client.PostAsync(
            "/theme", new FormUrlEncodedContent(new Dictionary<string, string> { ["theme"] = "dark" }));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("/logo-mark.svg", "image/svg+xml")]
    [InlineData("/logo.svg", "image/svg+xml")]
    [InlineData("/app.css", "text/css")]
    public async Task Theme_Assets_AreServedByTheApplication(string path, string type)
    {
        var response = await _app.NewBrowser().GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be(type);
    }

    // WCAG 2.2 AA: 4.5 to 1 for text, 3 to 1 for control borders and focus outlines.
    [Theory]
    [InlineData("text", "page", 4.5)]
    [InlineData("text", "surface", 4.5)]
    [InlineData("muted", "page", 4.5)]
    [InlineData("muted", "surface", 4.5)]
    [InlineData("accent", "page", 4.5)]
    [InlineData("accent", "surface", 4.5)]
    [InlineData("accent-strong", "page", 4.5)]
    [InlineData("on-accent", "accent", 4.5)]
    [InlineData("on-accent", "accent-strong", 4.5)]
    [InlineData("text", "success-surface", 4.5)]
    [InlineData("accent", "success-surface", 4.5)]
    [InlineData("text", "danger-surface", 4.5)]
    [InlineData("accent", "danger-surface", 4.5)]
    [InlineData("text", "warning-surface", 4.5)]
    [InlineData("warning", "surface", 3.0)]
    [InlineData("control-line", "surface", 3.0)]
    [InlineData("control-line", "page", 3.0)]
    [InlineData("danger", "surface", 3.0)]
    public async Task Theme_ColorPairs_MeetContrastInBothVariants(string foreground, string background, double minimum)
    {
        var css = await HtmlAsync(_app.NewBrowser(), "/app.css");
        var colors = ColorPattern().Matches(css)
            .ToDictionary(m => m.Groups[1].Value, m => new[] { m.Groups[2].Value, m.Groups[3].Value });

        for (var variant = 0; variant < 2; variant++)
        {
            var a = Luminance(colors[foreground][variant]);
            var b = Luminance(colors[background][variant]);
            var ratio = (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);

            ratio.Should().BeGreaterThanOrEqualTo(minimum, "{0} on {1}, variant {2}", foreground, background, variant);
        }
    }

    private static async Task<HttpResponseMessage> ChooseAsync(Browser browser, string theme, string returnUrl)
    {
        var token = Browser.Token(await HtmlAsync(browser, "/"));
        return await browser.Client.PostAsync("/theme", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["theme"] = theme,
            ["returnUrl"] = returnUrl,
            ["__RequestVerificationToken"] = token,
        }));
    }

    private static double Luminance(string hex)
    {
        double Channel(int offset)
        {
            var value = int.Parse(hex.AsSpan(offset, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(0)) + (0.7152 * Channel(2)) + (0.0722 * Channel(4));
    }

    [GeneratedRegex(@"--color-([a-z-]+): light-dark\(#([0-9a-f]{6}), #([0-9a-f]{6})\)")]
    private static partial Regex ColorPattern();
}
