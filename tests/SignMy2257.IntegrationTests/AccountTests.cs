using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace SignMy2257.IntegrationTests;

public sealed class AccountTests : IDisposable
{
    private readonly TestApp _app = new();

    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task Login_UnconfirmedAddress_IsRefused()
    {
        var browser = _app.NewBrowser();
        await browser.SubmitAsync("/account/register", "register",
            new() { ["Input.Email"] = "new@example.com", ["Input.Password"] = Browser.Password });

        var response = await browser.LoginAsync("new@example.com");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await browser.GetAsync("/companies")).StatusCode.Should().Be(HttpStatusCode.Found);
    }

    [Fact]
    public async Task Register_WithoutSmtpServer_AllowsSignInWithoutConfirmation()
    {
        using var app = new TestApp(settings: new() { ["SignMy2257:Smtp:Host"] = "", ["SignMy2257:Smtp:From"] = "" });
        var browser = app.NewBrowser();

        var response = await browser.SubmitAsync("/account/register", "register",
            new() { ["Input.Email"] = "local@example.com", ["Input.Password"] = Browser.Password });

        (await response.Content.ReadAsStringAsync()).Should().Contain("Registration is complete");
        (await browser.LoginAsync("local@example.com")).StatusCode.Should().Be(HttpStatusCode.Found);
        app.Logs.Lines.Should().Contain(line => line.Contains("No SMTP server is configured"));
    }

    [Fact]
    public async Task Security_AuthenticatorSetup_ShowsQrCodeAndKey()
    {
        using var app = new TestApp();
        var browser = app.NewBrowser();
        await browser.SignUpAsync(app, "qr@example.com");

        var html = await (await browser.GetAsync("/profile/security")).Content.ReadAsStringAsync();

        html.Should().Contain("src=\"data:image/png;base64,").And.Contain("id=\"authenticator-key\"");
    }

    [Fact]
    public void AuthenticatorSetup_Uri_CarriesAccountKeyAndIssuer()
    {
        var uri = SignMy2257.Web.Security.AuthenticatorSetup.Uri("a+b@example.com", "ABCD2345");

        uri.Should().Be("otpauth://totp/SignMy2257:a%2Bb%40example.com?secret=ABCD2345&issuer=SignMy2257&digits=6");
    }

    [Theory]
    [InlineData(11, false)]
    [InlineData(12, true)]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public async Task Register_PasswordLength_EnforcesLimits(int length, bool accepted)
    {
        var response = await _app.NewBrowser().SubmitAsync("/account/register", "register",
            new() { ["Input.Email"] = "len@example.com", ["Input.Password"] = new string('x', length) });

        (await response.Content.ReadAsStringAsync()).Contains("Check your email").Should().Be(accepted);
    }

    [Fact]
    public async Task Register_ExistingAddress_LooksTheSameAndSendsNotice()
    {
        await _app.NewBrowser().RegisterAsync(_app, "taken@example.com");

        var response = await _app.NewBrowser().SubmitAsync("/account/register", "register",
            new() { ["Input.Email"] = "taken@example.com", ["Input.Password"] = Browser.Password });

        (await response.Content.ReadAsStringAsync()).Should().Contain("Check your email");
        (await _app.LatestEmailAsync("taken@example.com")).Subject.Should().Contain("already have");
    }

    [Fact]
    public async Task Login_FiveFailures_LocksTheAccount()
    {
        var browser = _app.NewBrowser();
        await browser.RegisterAsync(_app, "lock@example.com");
        for (var i = 0; i < 5; i++)
        {
            await browser.LoginAsync("lock@example.com", "wrong password here");
        }

        var response = await browser.LoginAsync("lock@example.com");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Login_FourFailures_StillAllowsSignIn()
    {
        var browser = _app.NewBrowser();
        await browser.RegisterAsync(_app, "four@example.com");
        for (var i = 0; i < 4; i++)
        {
            await browser.LoginAsync("four@example.com", "wrong password here");
        }

        (await browser.LoginAsync("four@example.com")).StatusCode.Should().Be(HttpStatusCode.Found);
    }

    [Fact]
    public async Task ForgotPassword_KnownAndUnknownAddresses_ShowTheSameAnswer()
    {
        var browser = _app.NewBrowser();
        await browser.RegisterAsync(_app, "known@example.com");

        async Task<string> Ask(string email)
        {
            var response = await browser.SubmitAsync("/account/forgot-password", "forgot", new() { ["Input.Email"] = email });
            var html = await response.Content.ReadAsStringAsync();
            return Regex.Match(html, "<main.*</main>", RegexOptions.Singleline).Value;
        }

        (await Ask("known@example.com")).Should().Be(await Ask("unknown@example.com"));
    }

    [Fact]
    public async Task ResetPassword_FromEmailedLink_ReplacesThePassword()
    {
        var browser = _app.NewBrowser();
        await browser.RegisterAsync(_app, "reset@example.com");
        await browser.SubmitAsync("/account/forgot-password", "forgot", new() { ["Input.Email"] = "reset@example.com" });
        var link = TestApp.LinkIn(await _app.LatestEmailAsync("reset@example.com"));

        await browser.SubmitAsync(link, "reset", new() { ["Input.Password"] = "a brand new passphrase" });

        (await browser.LoginAsync("reset@example.com")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await browser.LoginAsync("reset@example.com", "a brand new passphrase")).StatusCode.Should().Be(HttpStatusCode.Found);
    }

    [Fact]
    public async Task Admin_RequiresConfiguredAddressAndSecondFactor()
    {
        var other = _app.NewBrowser();
        await other.SignUpAsync(_app, "someone@example.com");
        (await other.GetAsync("/admin")).Headers.Location!.OriginalString.Should().Contain("/account/denied");

        var admin = _app.NewBrowser();
        await admin.SignUpAsync(_app, TestApp.AdminEmail);
        (await admin.GetAsync("/admin")).Headers.Location!.OriginalString.Should().Contain("/account/denied");

        var security = await (await admin.GetAsync("/profile/security")).Content.ReadAsStringAsync();
        var key = Regex.Match(security, "id=\"authenticator-key\">([A-Z2-7]+)<").Groups[1].Value;
        await admin.SubmitAsync("/profile/security", "enable-2fa", new() { ["Enable.Code"] = Totp(key) });

        var signedIn = _app.NewBrowser();
        var password = await signedIn.LoginAsync(TestApp.AdminEmail);
        password.Headers.Location!.OriginalString.Should().Contain("/account/login-2fa");
        (await signedIn.GetAsync("/admin")).StatusCode.Should().Be(HttpStatusCode.Found);
        await signedIn.SubmitAsync("/account/login-2fa", "second-factor", new() { ["Input.Code"] = Totp(key) });

        (await signedIn.GetAsync("/admin")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task PasskeyOptions_RequireSignInForCreationAndAnAntiforgeryToken()
    {
        var browser = _app.NewBrowser();
        (await browser.Client.PostAsync("/account/passkey/request-options", null)).StatusCode
            .Should().Be(HttpStatusCode.BadRequest);
        await browser.SignUpAsync(_app, "key@example.com");
        var token = Browser.Token(await (await browser.GetAsync("/profile/security")).Content.ReadAsStringAsync());

        using var request = new HttpRequestMessage(HttpMethod.Post, "/account/passkey/creation-options");
        request.Headers.Add("RequestVerificationToken", token);
        var response = await browser.Client.SendAsync(request);

        var json = await response.Content.ReadAsStringAsync();
        json.Should().Contain("\"challenge\"").And.Contain("\"userVerification\":\"required\"")
            .And.Contain("signmy.example.com");
    }

    /// <summary>RFC 6238 with SHA-1, 30 second steps, and six digits.</summary>
    internal static string Totp(string base32Key)
    {
        var bits = string.Concat(base32Key.Select(c =>
            Convert.ToString("ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(c), 2).PadLeft(5, '0')));
        var key = Enumerable.Range(0, bits.Length / 8).Select(i => Convert.ToByte(bits.Substring(i * 8, 8), 2)).ToArray();
        var counter = BitConverter.GetBytes(DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        Array.Reverse(counter);
        var hash = HMACSHA1.HashData(key, counter);
        var offset = hash[^1] & 0x0f;
        var value = ((hash[offset] & 0x7f) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (value % 1_000_000).ToString("D6");
    }
}
