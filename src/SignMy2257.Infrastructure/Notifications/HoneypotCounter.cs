using Microsoft.Extensions.Options;

namespace SignMy2257.Infrastructure.Notifications;

/// <summary>
/// Counts decoy-path hits for each address in a window that starts at its first hit. It says so once when an address
/// reaches the threshold, so an address raises at most one notice per window. Addresses are held in memory only.
/// </summary>
public sealed class HoneypotCounter(IOptions<SignMyOptions> options, TimeProvider time)
{
    private const int MaxAddresses = 10_000;

    private readonly object _lock = new();
    private readonly Dictionary<string, (DateTimeOffset Start, int Count)> _hits = [];

    public int Threshold => options.Value.Pushover.HoneypotHits;

    public TimeSpan Window => TimeSpan.FromMinutes(options.Value.Pushover.HoneypotWindowMinutes);

    /// <summary>Records a hit and returns true when it is the one that reaches the threshold.</summary>
    public bool Hit(string address)
    {
        var now = time.GetUtcNow();
        lock (_lock)
        {
            if (_hits.Count >= MaxAddresses)
            {
                foreach (var stale in _hits.Where(h => now - h.Value.Start >= Window).Select(h => h.Key).ToList())
                {
                    _hits.Remove(stale);
                }

                // Beyond that many live addresses, new ones are not counted, which bounds the memory used.
                if (_hits.Count >= MaxAddresses)
                {
                    return false;
                }
            }

            var (start, count) = _hits.TryGetValue(address, out var known) && now - known.Start < Window
                ? known
                : (now, 0);
            count++;
            _hits[address] = (start, count);
            return count == Threshold;
        }
    }
}
