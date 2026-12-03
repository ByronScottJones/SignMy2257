using Microsoft.Extensions.Hosting;

namespace SignMy2257.Infrastructure.Notifications;

/// <summary>Sends each queued notice, in order, as it arrives.</summary>
public sealed class PushoverWorker(NotificationQueue queue, PushoverSender sender) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var notice in queue.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            await sender.SendAsync(notice, stoppingToken).ConfigureAwait(false);
        }
    }
}
