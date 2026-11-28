using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Email;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Productions;

namespace SignMy2257.Infrastructure;

/// <summary>Runs a unit of work on a timer and keeps running after an expected failure.</summary>
public abstract class PeriodicWorker(IServiceScopeFactory scopes, TimeSpan interval, ILogger logger) : BackgroundService
{
    protected abstract Task RunOnceAsync(IServiceProvider services, CancellationToken cancellationToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(interval);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await RunOnceAsync(scope.ServiceProvider, stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException
                or DbUpdateException or SetupException)
            {
                logger.LogError(ex, "Background task {Worker} failed and will retry", GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }
}

public sealed class OutboxWorker(IServiceScopeFactory scopes, ILogger<OutboxWorker> logger)
    : PeriodicWorker(scopes, TimeSpan.FromSeconds(5), logger)
{
    protected override Task RunOnceAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        services.GetRequiredService<OutboxProcessor>().ProcessDueAsync(cancellationToken);
}

/// <summary>
/// Deletes uploads and details that were never submitted, separate image files past their period, and files
/// that nothing refers to.
/// </summary>
public sealed class ImageCleanupWorker(IServiceScopeFactory scopes, ILogger<ImageCleanupWorker> logger)
    : PeriodicWorker(scopes, TimeSpan.FromHours(1), logger)
{
    protected override async Task RunOnceAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await services.GetRequiredService<UploadService>().CleanupAsync(cancellationToken).ConfigureAwait(false);
        await services.GetRequiredService<DraftService>().CleanupAsync(cancellationToken).ConfigureAwait(false);
        await services.GetRequiredService<SubmissionService>().RemoveOriginalsAsync(cancellationToken).ConfigureAwait(false);
        await services.GetRequiredService<UnreferencedFiles>().RemoveAsync(cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Sends deletion warnings, deletes expired productions, and clears up closed companies.</summary>
public sealed class RetentionWorker(IServiceScopeFactory scopes, ILogger<RetentionWorker> logger)
    : PeriodicWorker(scopes, TimeSpan.FromHours(1), logger)
{
    protected override async Task RunOnceAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await services.GetRequiredService<RetentionService>().RunAsync(cancellationToken).ConfigureAwait(false);
        await services.GetRequiredService<ClosureService>().PurgeAsync(cancellationToken).ConfigureAwait(false);
    }
}

public sealed class BackupWorker(IServiceScopeFactory scopes, ILogger<BackupWorker> logger)
    : PeriodicWorker(scopes, TimeSpan.FromHours(1), logger)
{
    protected override Task RunOnceAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        Task.Run(() => services.GetRequiredService<DatabaseBackup>().RunDaily(), cancellationToken);
}
