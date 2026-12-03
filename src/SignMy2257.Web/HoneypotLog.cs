using System.Globalization;
using System.Net;
using SignMy2257.Infrastructure.Storage;

namespace SignMy2257.Web;

/// <summary>
/// One line for each request to a decoy path, in a file that a tool on the host, such as fail2ban, can read
/// (REQ-SEC-9). The file is never pruned here: the host rotates it, and a new file is started when it is moved.
/// </summary>
public sealed class HoneypotLog(DataDirectory data, TimeProvider clock, ILogger<HoneypotLog> logger)
{
    private const int MaxPath = 100;
    private static readonly string[] Methods = ["GET", "HEAD", "POST", "PUT", "DELETE", "PATCH", "OPTIONS"];

    private readonly SemaphoreSlim _writing = new(1, 1);

    public string File => Path.Combine(data.Logs, "honeypot.log");

    /// <summary>
    /// The line for one hit: the time in UTC, the word <c>honeypot</c>, the client address, the method, and the
    /// path. Whatever the visitor sent is cut to a fixed set of characters, so one hit is always one line, and the
    /// query is left out because it may hold a token.
    /// </summary>
    public static string Line(DateTimeOffset when, IPAddress? client, string method, string path)
    {
        var address = client is null ? "unknown" : (client.IsIPv4MappedToIPv6 ? client.MapToIPv4() : client).ToString();
        var verb = Methods.Contains(method, StringComparer.OrdinalIgnoreCase) ? method.ToUpperInvariant() : "OTHER";
        var safe = new string([.. path.Take(MaxPath).Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '~' or '/' or '-' ? c : '?')]);
        return string.Create(CultureInfo.InvariantCulture, $"{when.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ} honeypot {address} {verb} {safe}");
    }

    /// <summary>Adds a line. A failure is reported without the line, and never stops the refusal.</summary>
    public async Task RecordAsync(IPAddress? client, string method, string path)
    {
        var line = Line(clock.GetUtcNow(), client, method, path);
        await _writing.WaitAsync();
        try
        {
            await System.IO.File.AppendAllTextAsync(File, line + "\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("The honeypot log could not be written: {Reason}", ex.GetType().Name);
        }
        finally
        {
            _writing.Release();
        }
    }
}
