using SignMy2257.Infrastructure.Notifications;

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

            var client = context.Connection.RemoteIpAddress;
            await context.RequestServices.GetRequiredService<HoneypotLog>().RecordAsync(
                client, context.Request.Method, context.Request.Path.Value ?? "/");
            var counter = context.RequestServices.GetRequiredService<HoneypotCounter>();
            if (counter.Hit(client?.ToString() ?? "unknown"))
            {
                // The notice names no address; the log has it.
                context.RequestServices.GetRequiredService<IAdminNotifier>().Notify(
                    "Honeypot hits",
                    $"{counter.Threshold} hits on decoy paths from one address within {counter.Window.TotalMinutes:0} minutes. See logs/honeypot.log.");
            }

            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.ContentType = "text/plain";
            // A body of its own keeps the not-found page handler from replacing the refusal.
            await context.Response.WriteAsync(Refusal, context.RequestAborted);
        });
}
