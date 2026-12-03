namespace SignMy2257.Web;

/// <summary>
/// Decoy paths that scanners and bots probe for and that no page of this site links to (REQ-SEC-9).
/// Every request to one, by any method, gets the same refusal, and one line is added to the honeypot log.
/// </summary>
public static class Honeypots
{
    /// <summary>Each path and everything beneath it. None may shadow a real route.</summary>
    public static readonly IReadOnlyList<string> Paths =
    [
        "/.aws",
        "/.env",
        "/.git",
        "/.ssh",
        "/actuator",
        "/admin.php",
        "/api",
        "/backup.sql",
        "/cgi-bin",
        "/config.php",
        "/phpmyadmin",
        "/server-status",
        "/vendor",
        "/wp-admin",
        "/wp-content",
        "/wp-includes",
        "/wp-login.php",
        "/xmlrpc.php",
    ];

    /// <summary>The body of every refusal.</summary>
    public const string Refusal = "Not found.";

    public static bool Matches(PathString path) =>
        Paths.Any(decoy => path.StartsWithSegments(decoy, StringComparison.OrdinalIgnoreCase));

    /// <summary>Answers decoy requests before routing, cookies, or any other work.</summary>
    public static void UseHoneypots(this WebApplication app) =>
        app.Use(async (context, next) =>
        {
            if (!Matches(context.Request.Path))
            {
                await next(context);
                return;
            }

            await context.RequestServices.GetRequiredService<HoneypotLog>().RecordAsync(
                context.Connection.RemoteIpAddress, context.Request.Method, context.Request.Path.Value ?? "/");
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.ContentType = "text/plain";
            // A body of its own keeps the not-found page handler from replacing the refusal.
            await context.Response.WriteAsync(Refusal, context.RequestAborted);
        });
}
