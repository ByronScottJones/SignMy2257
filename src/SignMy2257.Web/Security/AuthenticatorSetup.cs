using QRCoder;

namespace SignMy2257.Web.Security;

/// <summary>The setup link and QR code that authenticator apps read.</summary>
public static class AuthenticatorSetup
{
    private const string Issuer = "SignMy2257";

    public static string Uri(string email, string key) =>
        $"otpauth://totp/{Issuer}:{System.Uri.EscapeDataString(email)}?secret={key}&issuer={Issuer}&digits=6";

    /// <summary>A PNG data address, which the content security policy allows for images.</summary>
    public static string QrCodeImage(string uri)
    {
        using var data = QRCodeGenerator.GenerateQrCode(uri, QRCodeGenerator.ECCLevel.M);
        using var png = new PngByteQRCode(data);
        return "data:image/png;base64," + Convert.ToBase64String(png.GetGraphic(5));
    }
}
