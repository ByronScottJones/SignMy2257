using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using SignMy2257.Infrastructure.Persistence;

namespace SignMy2257.Web.Security;

/// <summary>Sign-out and the two calls the passkey script makes. All require an antiforgery token.</summary>
public static class AccountEndpoints
{
    public static void MapAccountEndpoints(this WebApplication app)
    {
        // The security page moved into the profile; old links and bookmarks still arrive.
        app.MapGet("/account/security", () => Results.LocalRedirect("/profile/security"));

        var account = app.MapGroup("/account").AddEndpointFilter(async (context, next) =>
        {
            var antiforgery = context.HttpContext.RequestServices.GetRequiredService<IAntiforgery>();
            return await antiforgery.IsRequestValidAsync(context.HttpContext)
                ? await next(context)
                : Results.BadRequest();
        });

        account.MapPost("/logout", async (SignInManager<AppUser> signIn) =>
        {
            await signIn.SignOutAsync();
            return Results.LocalRedirect("~/");
        });

        account.MapPost("/passkey/creation-options", async (HttpContext http, SignInManager<AppUser> signIn) =>
        {
            var user = await signIn.UserManager.GetUserAsync(http.User);
            if (user is null)
            {
                return Results.NotFound();
            }

            var name = user.Email ?? user.Id.ToString();
            var json = await signIn.MakePasskeyCreationOptionsAsync(new PasskeyUserEntity
            {
                Id = user.Id.ToString(),
                Name = name,
                DisplayName = name,
            });
            return Results.Content(json, "application/json");
        }).RequireAuthorization();

        // No user name is sent, so this cannot reveal whether an account exists.
        account.MapPost("/passkey/request-options", async (SignInManager<AppUser> signIn) =>
            Results.Content(await signIn.MakePasskeyRequestOptionsAsync(null), "application/json"));
    }
}
