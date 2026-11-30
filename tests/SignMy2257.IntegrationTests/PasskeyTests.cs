using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SignMy2257.IntegrationTests;

/// <summary>Registration and sign-in against a software authenticator.</summary>
public sealed class PasskeyTests : IDisposable
{
    private const string Origin = "https://localhost";
    private readonly TestApp _app = new();

    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task Passkey_AddedThenUsed_SignsIn()
    {
        using var device = new SoftwareAuthenticator();
        var browser = await SignedInAsync(Origin);

        var added = await AddAsync(browser, device, Origin);

        (await added.Content.ReadAsStringAsync()).Should().Contain("Passkey added.");

        var signIn = _app.NewBrowser();
        signIn.Client.DefaultRequestHeaders.Add("Origin", Origin);
        var options = await OptionsAsync(signIn, "/account/login", "request");
        var response = await signIn.SubmitAsync("/account/login", "passkey-login",
            new() { ["Passkey.Credential"] = device.Assert(options, Origin) });

        response.StatusCode.Should().Be(HttpStatusCode.Found);
        (await signIn.GetAsync("/companies")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Passkey_SubmittedWithOpaqueOrigin_IsRefusedAndLogged()
    {
        using var device = new SoftwareAuthenticator();
        var browser = await SignedInAsync("null");

        var response = await AddAsync(browser, device, Origin);

        (await response.Content.ReadAsStringAsync()).Should().Contain("could not be added");
        _app.Logs.Lines.Should().Contain(line => line.Contains("Passkey registration failed"));
    }

    [Fact]
    public async Task Pages_ReferrerPolicy_KeepsTheOriginOnOwnForms()
    {
        // "no-referrer" makes browsers post forms with "Origin: null", which passkeys reject.
        var response = await _app.NewBrowser().GetAsync("/account/login");

        response.Headers.GetValues("Referrer-Policy").Should().Equal("same-origin");
    }

    private async Task<Browser> SignedInAsync(string originHeader)
    {
        var browser = _app.NewBrowser();
        await browser.SignUpAsync(_app, "key@example.com");
        browser.Client.DefaultRequestHeaders.Add("Origin", originHeader);
        return browser;
    }

    private static async Task<HttpResponseMessage> AddAsync(Browser browser, SoftwareAuthenticator device, string origin)
    {
        var options = await OptionsAsync(browser, "/profile/security", "creation");
        return await browser.SubmitAsync("/profile/security", "add-passkey", new()
        {
            ["NewPasskey.Name"] = "Test key",
            ["NewPasskey.Credential"] = device.Create(options, origin),
        });
    }

    private static async Task<JsonElement> OptionsAsync(Browser browser, string page, string kind)
    {
        var token = Browser.Token(await (await browser.GetAsync(page)).Content.ReadAsStringAsync());
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/account/passkey/{kind}-options");
        request.Headers.Add("RequestVerificationToken", token);
        var response = await browser.Client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
    }
}

/// <summary>The parts of WebAuthn a platform authenticator performs, with an ES256 key and no attestation.</summary>
internal sealed class SoftwareAuthenticator : IDisposable
{
    // User present and user verified; the second adds "attested credential data follows".
    private const byte AssertionFlags = 0x05;
    private const byte CreationFlags = 0x45;

    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly byte[] _credentialId = RandomNumberGenerator.GetBytes(32);
    private string _userHandle = string.Empty;
    private string _relyingParty = string.Empty;

    public string Create(JsonElement options, string origin)
    {
        // The server always sends this option.
        _relyingParty = options.GetProperty("rp").GetProperty("id").GetString()!;
        // The server always sends this option.
        _userHandle = options.GetProperty("user").GetProperty("id").GetString()!;
        var point = _key.ExportParameters(false).Q;

        // COSE key: {1: 2 (EC2), 3: -7 (ES256), -1: 1 (P-256), -2: x, -3: y}
        byte[] publicKey = [0xa5, 0x01, 0x02, 0x03, 0x26, 0x20, 0x01, 0x21, 0x58, 0x20, .. point.X!, 0x22, 0x58, 0x20, .. point.Y!];
        byte[] authData = [.. Header(CreationFlags), .. new byte[16], 0, (byte)_credentialId.Length, .. _credentialId, .. publicKey];
        // {"fmt": "none", "attStmt": {}, "authData": bytes}
        byte[] attestation =
        [
            0xa3, 0x63, .. "fmt"u8, 0x64, .. "none"u8, 0x67, .. "attStmt"u8, 0xa0,
            0x68, .. "authData"u8, 0x59, (byte)(authData.Length >> 8), (byte)authData.Length, .. authData,
        ];

        return Credential(new
        {
            clientDataJSON = Encode(ClientData("webauthn.create", options, origin)),
            attestationObject = Encode(attestation),
            transports = new[] { "internal" },
        });
    }

    public string Assert(JsonElement options, string origin)
    {
        var clientData = ClientData("webauthn.get", options, origin);
        var authData = Header(AssertionFlags);
        var signature = _key.SignData(
            [.. authData, .. SHA256.HashData(clientData)], HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

        return Credential(new
        {
            clientDataJSON = Encode(clientData),
            authenticatorData = Encode(authData),
            signature = Encode(signature),
            userHandle = _userHandle,
        });
    }

    public void Dispose() => _key.Dispose();

    // Relying party hash, flags, and a signature counter of zero.
    private byte[] Header(byte flags) => [.. SHA256.HashData(Encoding.UTF8.GetBytes(_relyingParty)), flags, 0, 0, 0, 0];

    private static byte[] ClientData(string type, JsonElement options, string origin) => JsonSerializer.SerializeToUtf8Bytes(
        new { type, challenge = options.GetProperty("challenge").GetString(), origin, crossOrigin = false });

    private string Credential(object response) => JsonSerializer.Serialize(new
    {
        id = Encode(_credentialId),
        rawId = Encode(_credentialId),
        type = "public-key",
        authenticatorAttachment = "platform",
        clientExtensionResults = new { },
        response,
    });

    private static string Encode(byte[] value) => Base64Url.EncodeToString(value);
}
