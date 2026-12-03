using System.Threading.Channels;
using Microsoft.Extensions.Options;

namespace SignMy2257.Infrastructure.Notifications;

/// <summary>One instant notice for the administrators. It holds no personal data (REQ-SEC-5).</summary>
public sealed record AdminNotice(string Title, string Message);

/// <summary>Raises instant notices for administrators. Calling it never waits and never fails.</summary>
public interface IAdminNotifier
{
    void Notify(string title, string message);
}

/// <summary>
/// Holds notices until <see cref="PushoverWorker"/> sends them. When Pushover is not set up, notices are dropped. When
/// the queue is full, the oldest notice is dropped.
/// </summary>
public sealed class NotificationQueue(IOptions<SignMyOptions> options) : IAdminNotifier
{
    private const int Capacity = 100;

    private readonly Channel<AdminNotice> _channel = Channel.CreateBounded<AdminNotice>(
        new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    public ChannelReader<AdminNotice> Reader => _channel.Reader;

    public void Notify(string title, string message)
    {
        if (options.Value.Pushover.Enabled)
        {
            _channel.Writer.TryWrite(new AdminNotice(title, message));
        }
    }
}
