using System.Security.Claims;

namespace SignMy2257.Web.Security;

public static class SignedInUser
{
    /// <summary>The account id of a signed-in visitor.</summary>
    public static Guid UserId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new InvalidOperationException("The visitor is not signed in."));
}
