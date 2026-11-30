using Microsoft.AspNetCore.Components;
using SignMy2257.Web.Security;

namespace SignMy2257.Web.Components;

/// <summary>A page that reads the current request.</summary>
public abstract class RequestPage : ComponentBase
{
    [CascadingParameter]
    protected HttpContext HttpContext { get; set; } = default!; // The framework supplies it before the page runs.

    /// <summary>The signed-in account. Only pages that require sign-in may read it.</summary>
    protected Guid UserId => HttpContext.User.UserId();
}
