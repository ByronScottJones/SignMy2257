using System.Buffers.Text;
using System.Security.Cryptography;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Productions;

namespace SignMy2257.Web;

/// <summary>Ties uploaded images to the performer's browser, so a copied link cannot reveal them.</summary>
public static class UploadEndpoints
{
    private const string Cookie = "signmy-uploads";

    public static string? BrowserKey(HttpContext http) => http.Request.Cookies[Cookie];

    /// <summary>The browser's key, created and sent as a cookie when it has none.</summary>
    public static string EnsureBrowserKey(HttpContext http)
    {
        var key = BrowserKey(http);
        if (string.IsNullOrEmpty(key))
        {
            key = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        }

        http.Response.Cookies.Append(Cookie, key, new CookieOptions
        {
            Path = "/invite",
            MaxAge = UploadService.UnsubmittedLifetime,
            IsEssential = true,
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
        });
        return key;
    }

    public static void DeleteBrowserKey(HttpContext http) =>
        http.Response.Cookies.Delete(Cookie, new CookieOptions { Path = "/invite" });

    public static void MapUploads(this WebApplication app) =>
        app.MapGet("/invite/{token}/photos/{kind}/image",
            async (string token, string kind, bool? original, HttpContext http, UploadService uploads) =>
                Enum.TryParse<ImageKind>(kind, out var parsed) && Enum.IsDefined(parsed)
                && await uploads.ReadAsync(token, BrowserKey(http), parsed, original == true, http.RequestAborted) is { } image
                    ? Results.Bytes(image, "image/jpeg")
                    : Results.NotFound());
}
