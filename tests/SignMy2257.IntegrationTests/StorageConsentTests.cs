using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Infrastructure.Persistence;

namespace SignMy2257.IntegrationTests;

public sealed class StorageConsentTests : IDisposable
{
    private readonly TestApp _app = new();

    public void Dispose() => _app.Dispose();

    private static string[] SetCookies(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values) ? values.ToArray() : [];

    private static Task<HttpResponseMessage> AnswerAsync(
        Browser browser, string answer, string returnUrl = "/", string? site = "same-origin", string? origin = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/storage/answer")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["answer"] = answer,
                ["returnUrl"] = returnUrl,
            }),
        };
        if (site is not null)
        {
            request.Headers.Add("Sec-Fetch-Site", site);
        }

        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        return browser.Client.SendAsync(request);
    }

    private static int Forms(string html) => Regex.Matches(html, "<form").Count;

    [Theory]
    [InlineData("/", true)]
    [InlineData("/storage", true)]
    [InlineData("/account/login", false)]
    [InlineData("/account/register", false)]
    [InlineData("/account/forgot-password", false)]
    [InlineData("/account/resend", false)]
    [InlineData("/account/confirm?userId=x&code=y", false)]
    [InlineData("/account/reset-password", false)]
    [InlineData("/invite/some-token", false)]
    [InlineData("/invite/some-token/details", false)]
    [InlineData("/invite/some-token/photos/Face", false)]
    [InlineData("/nothing-here", false)]
    public async Task FirstVisit_StoresNothingAndOffersOnlyTheRequest(string path, bool open)
    {
        var response = await _app.NewBrowser(accepted: false).GetAsync(path);

        SetCookies(response).Should().BeEmpty();
        var html = await response.Content.ReadAsStringAsync();
        html.Should().Contain("action=\"/storage/answer\"").And.Contain("value=\"accept\"").And.Contain("value=\"decline\"");
        Forms(html).Should().Be(1);
        html.Should().NotContain("__RequestVerificationToken");
        if (!open)
        {
            html.Should().NotContain("<input id=");
        }
    }

    [Fact]
    public async Task WithoutAcceptance_FormsAreNotAccepted()
    {
        var accepted = _app.NewBrowser();
        var token = Browser.Token(await (await accepted.GetAsync("/account/register")).Content.ReadAsStringAsync());

        var response = await _app.NewBrowser(accepted: false).Client.PostAsync("/account/register",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["_handler"] = "register",
                ["__RequestVerificationToken"] = token,
                ["Input.Email"] = "someone@example.com",
                ["Input.Password"] = Browser.Password,
            }));

        response.StatusCode.Should().Be(HttpStatusCode.SeeOther);
        response.Headers.Location!.OriginalString.Should().Be("/storage");
        SetCookies(response).Should().BeEmpty();
        await using var scope = _app.Services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData("/account/register", "/account/register")]
    [InlineData("/join/abc?x=1", "/join/abc?x=1")]
    [InlineData("//evil.example.com", "/")]
    [InlineData("https://evil.example.com", "/")]
    [InlineData("/storage/declined", "/")]
    public async Task Accept_StoresOnlyTheAnswerAndReturns(string returnUrl, string expected)
    {
        var browser = _app.NewBrowser(accepted: false);

        var response = await AnswerAsync(browser, "accept", returnUrl);

        response.Headers.Location!.OriginalString.Should().Be(expected);
        SetCookies(response).Should().ContainSingle().Which.Should().StartWith("signmy-storage=accepted")
            .And.ContainEquivalentOf("httponly").And.ContainEquivalentOf("samesite=lax").And.ContainEquivalentOf("max-age=31536000");
        var html = await (await browser.GetAsync("/account/register")).Content.ReadAsStringAsync();
        html.Should().Contain("__RequestVerificationToken").And.NotContain("value=\"accept\"");
    }

    [Theory]
    [InlineData("cross-site", null, false)]
    [InlineData("same-site", null, false)]
    [InlineData(null, "https://evil.example.com", false)]
    [InlineData(null, null, false)]
    [InlineData(null, "https://localhost", true)]
    public async Task Answer_IsTakenOnlyFromThisSite(string? site, string? origin, bool taken)
    {
        var response = await AnswerAsync(_app.NewBrowser(accepted: false), "accept", "/", site, origin);

        response.StatusCode.Should().Be(taken ? HttpStatusCode.Found : HttpStatusCode.BadRequest);
        SetCookies(response).Should().HaveCount(taken ? 1 : 0);
    }

    [Fact]
    public async Task Decline_SignsOutRemovesStorageAndEndsOnAPageWithoutForms()
    {
        var browser = _app.NewBrowser();
        await browser.SignUpAsync(_app, "owner@example.com");
        (await browser.GetAsync("/companies")).StatusCode.Should().Be(HttpStatusCode.OK);

        var response = await AnswerAsync(browser, "decline");

        response.Headers.Location!.OriginalString.Should().Be("/storage/declined");
        response.Headers.GetValues("Clear-Site-Data").Single().Should().Be("\"cookies\", \"storage\"");
        var cookies = SetCookies(response);
        cookies.Should().OnlyContain(c => c.Contains("expires=Thu, 01 Jan 1970"));
        cookies.Should().Contain(c => c.StartsWith(".AspNetCore.Identity.Application="))
            .And.Contain(c => c.StartsWith("signmy-storage="))
            .And.Contain(c => c.StartsWith(".AspNetCore.Antiforgery"))
            .And.Contain(c => c.StartsWith("signmy-uploads=") && c.Contains("path=/invite"));
        (await browser.GetAsync("/companies")).StatusCode.Should().Be(HttpStatusCode.Found);
        var page = await browser.GetAsync("/storage/declined");
        SetCookies(page).Should().BeEmpty();
        var html = await page.Content.ReadAsStringAsync();
        html.Should().Contain("accounts cannot be created and forms cannot be completed").And.Contain("passkey")
            .And.NotContain("/account/login").And.NotContain("/account/register");
        Forms(html).Should().Be(0);
    }

    [Fact]
    public async Task ScannedRecordPage_CanBeReadBeforeAnswering()
    {
        var response = await _app.NewBrowser(accepted: false).GetAsync($"/record/{Guid.NewGuid()}");

        SetCookies(response).Should().BeEmpty();
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
