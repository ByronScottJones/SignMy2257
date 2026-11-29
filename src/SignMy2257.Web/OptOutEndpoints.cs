using SignMy2257.Infrastructure.Email;

namespace SignMy2257.Web;

/// <summary>The confirmation of an opt-out link (REQ-MSG-7).</summary>
public static class OptOutEndpoints
{
    public const string Path = "/opt-out";

    /// <summary>
    /// There is no antiforgery token, because that needs a cookie and a recipient need not accept any. The
    /// link in the address is the proof: only someone holding it can send this.
    /// </summary>
    public static void MapOptOut(this WebApplication app) =>
        app.MapPost($"{Path}/{{token}}/confirm", async (string token, SuppressionService suppressions, CancellationToken cancel) =>
            Results.LocalRedirect(await suppressions.BlockAsync(token, cancel) ? $"{Path}/done" : $"{Path}/{Uri.EscapeDataString(token)}"))
            .DisableAntiforgery();
}
