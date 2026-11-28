using System.Security.Claims;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Productions;

namespace SignMy2257.Web;

/// <summary>A signed-in performer's own saved images and PDF records.</summary>
public static class PerformerEndpoints
{
    public static void MapPerformerAccount(this WebApplication app)
    {
        var mine = app.MapGroup("/me").RequireAuthorization();
        mine.MapGet("/images/{kind}",
            async (string kind, HttpContext http, PerformerAccountService accounts) =>
                Enum.TryParse<ImageKind>(kind, out var parsed) && Enum.IsDefined(parsed)
                && await accounts.ReadImageAsync(UserId(http.User), parsed, http.RequestAborted) is { } image
                    ? Results.Bytes(image, "image/jpeg")
                    : Results.NotFound());
        mine.MapGet("/records/{submissionId:guid}/pdf",
            async (Guid submissionId, HttpContext http, PerformerAccountService accounts) =>
                await accounts.ReadPdfAsync(UserId(http.User), submissionId, http.RequestAborted) is { } file
                    ? Results.File(file.Content, file.ContentType, file.FileName)
                    : Results.NotFound());
    }

    /// <summary>The signed-in account, or null for a visitor who is not signed in.</summary>
    public static Guid? AccountId(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true && Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? id
            : null;

    private static Guid UserId(ClaimsPrincipal user) =>
        AccountId(user) ?? throw new InvalidOperationException("The route requires a signed-in account.");
}
