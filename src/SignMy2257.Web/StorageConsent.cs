using Microsoft.AspNetCore.Identity;
using SignMy2257.Infrastructure.Persistence;

namespace SignMy2257.Web;

/// <summary>
/// Nothing is stored in a visitor's browser until they accept (REQ-SEC-8). Declining ends their visit.
/// </summary>
public static class StorageConsent
{
    public const string Cookie = "signmy-storage";
    public const string Value = "accepted";
    private const string AnswerPath = "/storage/answer";

    public static bool Accepted(HttpContext http) => http.Request.Cookies[Cookie] == Value;

    /// <summary>
    /// Without acceptance, nothing can be sent to the application except the answer itself, and no response
    /// sets a cookie. Add it before anything that reads a form or writes a cookie.
    /// </summary>
    public static void UseStorageConsent(this WebApplication app) =>
        app.Use((context, next) =>
        {
            var request = context.Request;
            if (Accepted(context) || request.Path.Equals(AnswerPath, StringComparison.OrdinalIgnoreCase))
            {
                return next(context);
            }

            // Opting out stores nothing in the browser, so it does not wait for an answer.
            if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method)
                && !request.Path.StartsWithSegments(OptOutEndpoints.Path))
            {
                context.Response.StatusCode = StatusCodes.Status303SeeOther;
                context.Response.Headers.Location = "/storage";
                return Task.CompletedTask;
            }

            context.Response.OnStarting(() =>
            {
                context.Response.Headers.Remove("Set-Cookie");
                return Task.CompletedTask;
            });
            return next(context);
        });

    public static void MapStorageConsent(this WebApplication app) =>
        app.MapPost(AnswerPath, async (HttpContext http, SignInManager<AppUser> signIn) =>
        {
            // There is no antiforgery token here, because that needs a cookie. Only this site's pages may answer.
            if (!FromThisSite(http.Request) || !http.Request.HasFormContentType)
            {
                return Refuse();
            }

            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            switch (form["answer"].ToString())
            {
                case "accept":
                    http.Response.Cookies.Append(Cookie, Value, new CookieOptions
                    {
                        MaxAge = TimeSpan.FromDays(365),
                        IsEssential = true,
                        HttpOnly = true,
                        SameSite = SameSiteMode.Lax,
                    });
                    var back = form["returnUrl"].ToString();
                    var local = back is ['/', ..] && !back.StartsWith("//") && !back.Contains('\\')
                        && !back.StartsWith("/storage", StringComparison.OrdinalIgnoreCase);
                    return Results.LocalRedirect(local ? back : "/");
                case "decline":
                    await ForgetAsync(http, signIn);
                    return Results.LocalRedirect("/storage/declined");
                default:
                    return Refuse();
            }
        }).DisableAntiforgery();

    // A body of its own keeps the status page handler from replacing the refusal.
    private static IResult Refuse() => Results.Text(
        "That answer was not accepted. Open the Cookies and storage page and answer there.",
        statusCode: StatusCodes.Status400BadRequest);

    private static bool FromThisSite(HttpRequest request)
    {
        var site = request.Headers["Sec-Fetch-Site"].ToString();
        if (site.Length > 0)
        {
            return site == "same-origin";
        }

        // Older browsers name only the origin.
        return string.Equals(
            request.Headers.Origin.ToString(), $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task ForgetAsync(HttpContext http, SignInManager<AppUser> signIn)
    {
        await signIn.SignOutAsync();
        foreach (var name in http.Request.Cookies.Keys.Append(Cookie).Distinct())
        {
            http.Response.Cookies.Delete(name);
        }

        // A cookie limited to a path is not sent here, so it is removed by name and path.
        UploadEndpoints.DeleteBrowserKey(http);
        // Also removes cookies this request cannot name, such as download receipts.
        http.Response.Headers["Clear-Site-Data"] = "\"cookies\", \"storage\"";
    }
}
