using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using SignMy2257.Infrastructure;
using SignMy2257.Infrastructure.Persistence;

namespace SignMy2257.Web.Security;

public static class AccountPolicy
{
    public const int MinPasswordLength = 12;
    public const int MaxPasswordLength = 128;
    public const int MaxFailedAttempts = 5;
    public static readonly TimeSpan LockoutPeriod = TimeSpan.FromMinutes(15);
    public const string AdminRole = "Administrator";
    public const string AdminPolicy = "AdminWithSecondFactor";

    /// <summary>The claim Identity adds after a second factor; passkey sign-in adds it too.</summary>
    public static Claim SecondFactor => new("amr", "mfa");
}

public static class AccountSecurity
{
    public static void AddAccountSecurity(this IServiceCollection services, SignMyOptions options, bool isDevelopment)
    {
        var secure = isDevelopment ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.AddAuthorizationBuilder().AddPolicy(AccountPolicy.AdminPolicy, policy => policy
            .RequireRole(AccountPolicy.AdminRole)
            .RequireClaim(AccountPolicy.SecondFactor.Type, AccountPolicy.SecondFactor.Value));

        services.AddIdentityCore<AppUser>(identity =>
            {
                identity.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
                identity.User.RequireUniqueEmail = true;
                identity.SignIn.RequireConfirmedEmail = true;
                identity.Password.RequiredLength = AccountPolicy.MinPasswordLength;
                identity.Password.RequireDigit = false;
                identity.Password.RequireLowercase = false;
                identity.Password.RequireUppercase = false;
                identity.Password.RequireNonAlphanumeric = false;
                identity.Lockout.MaxFailedAccessAttempts = AccountPolicy.MaxFailedAttempts;
                identity.Lockout.DefaultLockoutTimeSpan = AccountPolicy.LockoutPeriod;
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddUserManager<WindowedLockoutUserManager>()
            .AddSignInManager()
            .AddDefaultTokenProviders()
            .AddPasswordValidator<MaximumLengthValidator>();

        services.Configure<IdentityPasskeyOptions>(passkeys =>
        {
            passkeys.ServerDomain = new Uri(options.PublicBaseUrl ?? "https://localhost").Host;
            passkeys.UserVerificationRequirement = "required";
            passkeys.ResidentKeyRequirement = "preferred";
        });
        services.ConfigureApplicationCookie(cookie =>
        {
            cookie.LoginPath = "/account/login";
            cookie.AccessDeniedPath = "/account/denied";
            cookie.Cookie.SecurePolicy = secure;
        });
        services.Configure<SecurityStampValidatorOptions>(stamp =>
        {
            // A password change ends other sessions within this period.
            stamp.ValidationInterval = TimeSpan.FromMinutes(5);
            stamp.OnRefreshingPrincipal = context =>
            {
                if (context.CurrentPrincipal?.HasClaim(c => c.Type == "amr" && c.Value == "mfa") == true
                    && context.NewPrincipal?.Identity is ClaimsIdentity identity
                    && !context.NewPrincipal.HasClaim(c => c.Type == "amr" && c.Value == "mfa"))
                {
                    identity.AddClaim(AccountPolicy.SecondFactor);
                }

                return Task.CompletedTask;
            };
        });
        services.AddAntiforgery(antiforgery =>
        {
            antiforgery.Cookie.SecurePolicy = secure;
            antiforgery.HeaderName = "RequestVerificationToken";
        });
        services.AddScoped<AdminRole>();
        services.AddScoped<AccountEmails>();
    }
}

public sealed class MaximumLengthValidator : IPasswordValidator<AppUser>
{
    public Task<IdentityResult> ValidateAsync(UserManager<AppUser> manager, AppUser user, string? password) =>
        Task.FromResult(password?.Length > AccountPolicy.MaxPasswordLength
            ? IdentityResult.Failed(new IdentityError
            {
                Code = "PasswordTooLong",
                Description = $"Passwords must be at most {AccountPolicy.MaxPasswordLength} characters.",
            })
            : IdentityResult.Success);
}

/// <summary>Counts only failures that fall within 15 minutes of each other (REQ-AUTH-4).</summary>
public sealed class WindowedLockoutUserManager(
    IUserStore<AppUser> store, IOptions<IdentityOptions> options, IPasswordHasher<AppUser> hasher,
    IEnumerable<IUserValidator<AppUser>> userValidators, IEnumerable<IPasswordValidator<AppUser>> passwordValidators,
    ILookupNormalizer normalizer, IdentityErrorDescriber errors, IServiceProvider services,
    ILogger<UserManager<AppUser>> logger, TimeProvider time)
    : UserManager<AppUser>(store, options, hasher, userValidators, passwordValidators, normalizer, errors, services, logger)
{
    public override async Task<IdentityResult> AccessFailedAsync(AppUser user)
    {
        var now = time.GetUtcNow().UtcDateTime;
        if (user.LastAccessFailureUtc is { } last && now - last > AccountPolicy.LockoutPeriod)
        {
            user.AccessFailedCount = 0;
        }

        user.LastAccessFailureUtc = now;
        return await base.AccessFailedAsync(user);
    }
}

/// <summary>Grants the administrator role to the configured, confirmed address only (REQ-AUTH-6).</summary>
public sealed class AdminRole(
    UserManager<AppUser> users, RoleManager<IdentityRole<Guid>> roles, IOptions<SignMyOptions> options)
{
    public async Task EnsureConfiguredAsync()
    {
        if (!string.IsNullOrWhiteSpace(options.Value.AdminEmail)
            && await users.FindByEmailAsync(options.Value.AdminEmail) is { } user)
        {
            await EnsureAsync(user);
        }
    }

    public async Task EnsureAsync(AppUser user)
    {
        if (!user.EmailConfirmed
            || !string.Equals(user.Email, options.Value.AdminEmail, StringComparison.OrdinalIgnoreCase)
            || await users.IsInRoleAsync(user, AccountPolicy.AdminRole))
        {
            return;
        }

        if (!await roles.RoleExistsAsync(AccountPolicy.AdminRole))
        {
            Check(await roles.CreateAsync(new IdentityRole<Guid>(AccountPolicy.AdminRole) { Id = Guid.NewGuid() }));
        }

        Check(await users.AddToRoleAsync(user, AccountPolicy.AdminRole));
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new SetupException("The administrator role could not be assigned.");
        }
    }
}
