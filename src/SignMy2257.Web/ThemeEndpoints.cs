using Microsoft.AspNetCore.Antiforgery;

namespace SignMy2257.Web;

/// <summary>The visitor's choice of light or dark, kept in a cookie so it needs no script (REQ-UI-3).</summary>
public static class Theme
{
    public const string Cookie = "theme";

    /// <summary>"light" or "dark", or null to follow the system.</summary>
    public static string? Parse(string? value) => value is "light" or "dark" ? value : null;

    public static void MapTheme(this WebApplication app) =>
        app.MapPost("/theme", async (HttpContext http, IAntiforgery antiforgery) =>
        {
            if (!await antiforgery.IsRequestValidAsync(http))
            {
                return Results.BadRequest();
            }

            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            if (Parse(form["theme"]) is { } theme)
            {
                http.Response.Cookies.Append(Cookie, theme, new CookieOptions
                {
                    MaxAge = TimeSpan.FromDays(365),
                    IsEssential = true,
                    SameSite = SameSiteMode.Lax,
                });
            }
            else
            {
                http.Response.Cookies.Delete(Cookie);
            }

            // Only paths on this site are followed.
            var back = form["returnUrl"].ToString();
            var local = back is ['/', ..] && !back.StartsWith("//") && !back.Contains('\\');
            return Results.LocalRedirect(local ? back : "/");
        });
}
