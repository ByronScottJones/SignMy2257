using System.Threading.RateLimiting;
using Microsoft.AspNetCore.CookiePolicy;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SignMy2257.Infrastructure;
using SignMy2257.Infrastructure.Accounts;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Email;
using SignMy2257.Infrastructure.Images;
using SignMy2257.Infrastructure.Notifications;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Productions;
using SignMy2257.Infrastructure.Security;
using SignMy2257.Infrastructure.Storage;
using SignMy2257.Web.Components;
using SignMy2257.Web.Security;

namespace SignMy2257.Web;

public static class AppSetup
{
    public static WebApplication Build(WebApplicationBuilder builder)
    {
        var isDevelopment = builder.Environment.IsDevelopment();
        var section = builder.Configuration.GetSection(SignMyOptions.Section);
        var options = new SignMyOptions();
        try
        {
            section.Bind(options);
        }
        catch (InvalidOperationException ex)
        {
            // The binder message names the key; the value is left out.
            throw new SetupException($"Invalid configuration: {ex.Message.Split('.')[0]}.", ex);
        }

        if (isDevelopment && section[nameof(SignMyOptions.DataPath)] is null)
        {
            options.DataPath = "Data";
        }

        var errors = options.Validate(isDevelopment);
        var rateLimit = int.TryParse(section["RateLimitPerMinute"] ?? "20", out var parsed) ? parsed : 0;
        if (rateLimit < 1)
        {
            errors = [.. errors, "SignMy2257:RateLimitPerMinute must be a positive number."];
        }

        if (errors.Count > 0)
        {
            throw new SetupException("Invalid configuration: " + string.Join(" ", errors));
        }

        var data = new DataDirectory(options.DataPath);
        var cipher = EnvelopeCipher.FromKeyFile(options.MasterKeyFile ?? string.Empty);

        builder.Logging.ClearProviders();
        builder.Logging.AddJsonConsole();

        var services = builder.Services;
        services.AddSingleton<IOptions<SignMyOptions>>(Options.Create(options));
        services.AddSingleton(data);
        services.AddSingleton(cipher);
        services.AddSingleton(TimeProvider.System);

        // "Default Timeout" bounds how long a busy database is retried.
        services.AddDbContext<AppDbContext>(db => db.UseSqlite($"Data Source={data.Database};Foreign Keys=True;Default Timeout=5"));
        services.AddScoped<DatabaseBackup>();
        services.AddScoped<UnreferencedFiles>();
        services.AddScoped<DatabaseInitializer>();
        services.AddScoped<AuditLog>();
        services.AddScoped<SuppressionService>();
        services.AddScoped<Outbox>();
        services.AddScoped<OutboxProcessor>();
        services.AddScoped<PerformerMailer>();
        services.AddScoped<EmailLimitService>();
        services.AddScoped<DigestService>();
        services.AddScoped<CompanyService>();
        services.AddScoped<ClosureService>();
        services.AddScoped<AdminCompanyService>();
        services.AddScoped<PlanService>();
        services.AddScoped<ProductionService>();
        services.AddScoped<InvitationService>();
        services.AddScoped<UploadService>();
        services.AddScoped<DraftService>();
        services.AddScoped<SubmissionService>();
        services.AddScoped<ReviewService>();
        services.AddScoped<CoProducerService>();
        services.AddScoped<RecordExportService>();
        services.AddScoped<DeletionService>();
        services.AddScoped<RetentionService>();
        services.AddSingleton<DeletionCodes>();
        services.AddScoped<PerformerAccountService>();
        services.AddScoped<AccountDeletionService>();
        services.AddScoped<ProfileService>();
        services.AddSingleton<Receipts>();
        services.AddSingleton<HoneypotLog>();
        services.AddSingleton<HoneypotCounter>();
        services.AddSingleton<NotificationQueue>();
        services.AddSingleton<IAdminNotifier>(sp => sp.GetRequiredService<NotificationQueue>());
        services.AddHttpClient<PushoverSender>(client => client.Timeout = TimeSpan.FromSeconds(10));
        // Uploads are buffered in memory, so unprocessed images are not written to temporary files.
        services.Configure<FormOptions>(form => form.MemoryBufferThreshold = (int)MaxUploadRequest);
        services.AddSingleton<EncryptedFileStore>();
        if (!options.EmailDeliveryEnabled)
        {
            services.AddSingleton<IEmailSender, FileEmailSender>();
        }
        else
        {
            services.AddSingleton<IEmailSender, SmtpEmailSender>();
        }

        services.AddHostedService<OutboxWorker>();
        services.AddHostedService<PushoverWorker>();
        services.AddHostedService<BackupWorker>();
        services.AddHostedService<ImageCleanupWorker>();
        services.AddHostedService<RetentionWorker>();

        services.AddDataProtection()
            .SetApplicationName("SignMy2257")
            .PersistKeysToFileSystem(new DirectoryInfo(data.Keys));
        services.Configure<KeyManagementOptions>(keys => keys.XmlEncryptor = new MasterKeyXmlEncryptor(cipher));

        services.AddAccountSecurity(options, isDevelopment);
        services.AddRazorComponents();
        services.AddCascadingAuthenticationState();
        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            // A body of its own keeps the not-found page handler from replacing the 429.
            limiter.OnRejected = async (context, token) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = "60";
                context.HttpContext.Response.ContentType = "text/plain";
                await context.HttpContext.Response.WriteAsync("Too many requests. Wait a minute and try again.", token);
            };
            limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                IsRateLimited(context.Request)
                    ? RateLimitPartition.GetFixedWindowLimiter(
                        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                        _ => new FixedWindowRateLimiterOptions { PermitLimit = rateLimit, Window = TimeSpan.FromMinutes(1) })
                    : RateLimitPartition.GetNoLimiter(string.Empty));
        });

        var proxies = options.ProxyNetworks();
        if (proxies.Count > 0)
        {
            services.Configure<ForwardedHeadersOptions>(forwarded =>
            {
                forwarded.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                forwarded.KnownProxies.Clear();
                forwarded.KnownIPNetworks.Clear();
                foreach (var network in proxies)
                {
                    forwarded.KnownIPNetworks.Add(network);
                }
            });
        }

        var app = builder.Build();

        // With no configured proxy the middleware is left out: forwarded headers are never trusted.
        if (proxies.Count > 0)
        {
            app.UseForwardedHeaders();
        }

        app.UseExceptionHandler("/error", createScopeForErrors: true);
        app.UseHoneypots();
        app.Use(async (context, next) =>
        {
            var headers = context.Response.Headers;
            headers.ContentSecurityPolicy =
                "default-src 'self'; img-src 'self' data:; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
            headers.XContentTypeOptions = "nosniff";
            // Not "no-referrer": browsers would then post forms with "Origin: null", which passkeys reject.
            headers["Referrer-Policy"] = "same-origin";
            // The exact values antiforgery requires, so that it does not override them with a warning.
            headers.CacheControl = "no-cache, no-store";
            headers.Pragma = "no-cache";
            if (!isDevelopment && !context.Request.IsHttps && !context.Request.Path.StartsWithSegments("/health"))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsync("HTTPS is required.");
                return;
            }

            await next(context);
        });
        if (!isDevelopment)
        {
            app.UseHsts();
        }

        app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
        app.UseCookiePolicy(new CookiePolicyOptions
        {
            HttpOnly = HttpOnlyPolicy.Always,
            Secure = isDevelopment ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always,
            MinimumSameSitePolicy = SameSiteMode.Lax,
        });
        app.UseStaticFiles();
        app.UseRouting();
        app.UseRateLimiter();
        app.Use((context, next) =>
        {
            // Only invitation and saved photo pages accept images; elsewhere the server default applies.
            if ((context.Request.Path.StartsWithSegments("/invite") || context.Request.Path.StartsWithSegments("/profile/saved"))
                && context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            {
                limit.MaxRequestBodySize = MaxUploadRequest;
            }

            return next(context);
        });
        app.UseStorageConsent();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseAntiforgery();

        app.MapRazorComponents<App>();
        app.MapAccountEndpoints();
        app.MapTheme();
        app.MapStorageConsent();
        app.MapOptOut();
        app.MapUploads();
        app.MapRecords();
        app.MapPerformerAccount();
        app.MapGet("/health/live", () => Results.Text("Healthy"));
        app.MapGet("/health/ready", async (AppDbContext db, DataDirectory directory, EnvelopeCipher key, CancellationToken token) =>
            await ReadinessCheck.IsReadyAsync(db, directory, key, token)
                ? Results.Text("Healthy")
                : Results.Text("Unhealthy", statusCode: StatusCodes.Status503ServiceUnavailable));
        return app;
    }

    /// <summary>Runs the startup checks. The returned lock must be held while the app runs.</summary>
    public static async Task<IDisposable> InitializeAsync(WebApplication app)
    {
        var data = app.Services.GetRequiredService<DataDirectory>();
        if (app.Environment.IsProduction()
            && Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") == "true"
            && File.Exists("/proc/self/mountinfo")
            && !DataDirectory.IsOnMountedVolume(File.ReadLines("/proc/self/mountinfo"), data.Root))
        {
            throw new SetupException("The data directory is not a mounted volume.");
        }

        if (!app.Services.GetRequiredService<IOptions<SignMyOptions>>().Value.EmailDeliveryEnabled)
        {
            app.Logger.LogWarning(
                "No SMTP server is configured: new accounts skip email confirmation and messages are written to the data directory");
        }

        data.Prepare();
        var instanceLock = data.AcquireInstanceLock();
        try
        {
            data.VerifyKey(app.Services.GetRequiredService<EnvelopeCipher>());
            await using var scope = app.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<DatabaseInitializer>()
                .InitializeAsync(app.Lifetime.ApplicationStopping);
            await scope.ServiceProvider.GetRequiredService<AdminRole>().EnsureConfiguredAsync();
            // Release the directory as soon as the host has stopped, before the process exits.
            app.Lifetime.ApplicationStopped.Register(instanceLock.Dispose);
            return instanceLock;
        }
        catch (Exception ex)
        {
            instanceLock.Dispose();
            if (ex is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
            {
                throw new SetupException($"The database could not be prepared ({ex.GetType().Name}).", ex);
            }

            throw;
        }
    }

    // One image and the form fields.
    private const long MaxUploadRequest = ImageProcessor.MaxBytes + 1_048_576L;

    // Sign-in, registration, reset, and invitation actions (REQ-SEC-7).
    private static bool IsRateLimited(HttpRequest request) =>
        request.Path.StartsWithSegments("/join")
        || request.Path.StartsWithSegments("/co-producer")
        || (HttpMethods.IsPost(request.Method) && request.Path.StartsWithSegments(OptOutEndpoints.Path))
        // Image previews are left out: one page shows several, and the token cannot be guessed.
        || (request.Path.StartsWithSegments("/invite")
            && !(HttpMethods.IsGet(request.Method) && request.Path.Value?.EndsWith("/image", StringComparison.Ordinal) == true))
        || (HttpMethods.IsPost(request.Method)
            && request.Path.StartsWithSegments("/productions")
            // A path that starts with these segments has a value.
            && (request.Path.Value!.EndsWith("/performers", StringComparison.OrdinalIgnoreCase)
                || request.Path.Value.EndsWith("/producers", StringComparison.OrdinalIgnoreCase)
                || request.Path.Value.Contains("/submissions/", StringComparison.OrdinalIgnoreCase)))
        || (HttpMethods.IsPost(request.Method)
            && (request.Path.StartsWithSegments("/account")
                || request.Path.StartsWithSegments("/profile/security")
                || request.Path.StartsWithSegments("/profile/saved")
                || (request.Path.StartsWithSegments("/companies") && request.Path.Value?.EndsWith("/members", StringComparison.OrdinalIgnoreCase) == true)));
}
