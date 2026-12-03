using System.Globalization;
using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace SignMy2257.Infrastructure.Notifications;

/// <summary>
/// Posts one notice to Pushover's message API. A notice that cannot be delivered after the retries is logged, without
/// its text or the secrets, and dropped. The daily limit keeps the free quota from being used up.
/// </summary>
public sealed class PushoverSender(
    HttpClient http, IOptions<SignMyOptions> options, TimeProvider time, ILogger<PushoverSender> logger)
{
    public const string Endpoint = "https://api.pushover.net/1/messages.json";
    public const int MaxMessage = 1024;
    public const int MaxTitle = 250;

    private static readonly TimeSpan[] Waits = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10)];

    private readonly object _count = new();
    private DateOnly _day;
    private int _sentToday;
    private (string Token, string Key)? _secrets;

    /// <summary>How long to wait between attempts; tests replace it.</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = Task.Delay;

    /// <summary>Returns true when Pushover accepted the notice.</summary>
    public async Task<bool> SendAsync(AdminNotice notice, CancellationToken cancellationToken)
    {
        var settings = options.Value.Pushover;
        if (!settings.Enabled || !TryTakeSlot(settings.DailyLimit))
        {
            return false;
        }

        if (!await ReadSecretsAsync(settings, cancellationToken).ConfigureAwait(false) || _secrets is not { } secrets)
        {
            return false;
        }

        for (var attempt = 0; ; attempt++)
        {
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["token"] = secrets.Token,
                ["user"] = secrets.Key,
                ["title"] = Cut(notice.Title, MaxTitle),
                ["message"] = Cut(notice.Message, MaxMessage),
            });
            string reason;
            try
            {
                using var response = await http.PostAsync(Endpoint, form, cancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    return true;
                }

                var status = (int)response.StatusCode;
                reason = status.ToString(CultureInfo.InvariantCulture);
                // Only a full quota (429) or a server fault can pass; any other refusal would be refused again.
                if (response.StatusCode != HttpStatusCode.TooManyRequests && status < 500)
                {
                    logger.LogWarning("Pushover refused a notice with status {Status}", reason);
                    return false;
                }
            }
            catch (HttpRequestException)
            {
                reason = "unreachable";
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                reason = "timeout";
            }

            if (attempt >= Waits.Length)
            {
                logger.LogWarning("A Pushover notice was dropped after {Attempts} attempts: {Reason}", attempt + 1, reason);
                return false;
            }

            await Delay(Waits[attempt], cancellationToken).ConfigureAwait(false);
        }
    }

    private bool TryTakeSlot(int limit)
    {
        lock (_count)
        {
            var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
            if (today != _day)
            {
                _day = today;
                _sentToday = 0;
            }

            if (_sentToday >= limit)
            {
                if (_sentToday == limit)
                {
                    logger.LogWarning("The daily limit of Pushover notices was reached; the rest are dropped until tomorrow");
                    _sentToday++;
                }

                return false;
            }

            _sentToday++;
            return true;
        }
    }

    private async Task<bool> ReadSecretsAsync(PushoverOptions settings, CancellationToken cancellationToken)
    {
        if (_secrets is not null)
        {
            return true;
        }

        if (settings.TokenFile is not { } tokenFile || settings.GroupKeyFile is not { } keyFile)
        {
            return false;
        }

        try
        {
            var token = (await File.ReadAllTextAsync(tokenFile, cancellationToken).ConfigureAwait(false)).Trim();
            var key = (await File.ReadAllTextAsync(keyFile, cancellationToken).ConfigureAwait(false)).Trim();
            if (token.Length == 0 || key.Length == 0)
            {
                logger.LogWarning("The Pushover token or group key file is empty");
                return false;
            }

            _secrets = (token, key);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("The Pushover token or group key file could not be read: {Reason}", ex.GetType().Name);
            return false;
        }
    }

    private static string Cut(string text, int max) => text.Length <= max ? text : string.Concat(text.AsSpan(0, max - 1), "…");
}
