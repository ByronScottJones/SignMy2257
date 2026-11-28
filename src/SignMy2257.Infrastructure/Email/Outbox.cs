using System.Net.Sockets;
using System.Text.Json;
using MailKit;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MimeKit;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Security;

namespace SignMy2257.Infrastructure.Email;

/// <summary>Queues email in the database so that delivery survives a restart (REQ-MSG-5).</summary>
public sealed class Outbox(AppDbContext db, EnvelopeCipher cipher, TimeProvider time)
{
    /// <summary>Adds the message to the caller's unit of work and returns its identifier.</summary>
    public Guid Add(string kind, EmailMessage message)
    {
        var id = Guid.NewGuid();
        var now = time.GetUtcNow().UtcDateTime;
        db.Outbox.Add(new OutboxMessage
        {
            Id = id,
            Kind = kind,
            PayloadProtected = cipher.Protect(JsonSerializer.Serialize(message), Context(id)),
            CreatedUtc = now,
            NextAttemptUtc = now,
        });
        return id;
    }

    public EmailMessage Open(OutboxMessage row) =>
        JsonSerializer.Deserialize<EmailMessage>(cipher.Unprotect(
            row.PayloadProtected ?? throw new InvalidOperationException("The message has no payload."), Context(row.Id)))
        ?? throw new InvalidOperationException("The message payload is empty.");

    private static string Context(Guid id) => $"outbox:{id:D}";
}

/// <summary>Sends due messages, retrying a failure up to five times with exponential backoff.</summary>
public sealed class OutboxProcessor(
    AppDbContext db, Outbox outbox, IEmailSender sender, TimeProvider time, ILogger<OutboxProcessor> logger)
{
    public const int MaxRetries = 5;

    public async Task ProcessDueAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var due = await db.Outbox
            .Where(m => m.SentUtc == null && m.FailedUtc == null && m.NextAttemptUtc <= now)
            .OrderBy(m => m.NextAttemptUtc)
            .Take(20)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var row in due)
        {
            try
            {
                await sender.SendAsync(outbox.Open(row), cancellationToken).ConfigureAwait(false);
                row.SentUtc = time.GetUtcNow().UtcDateTime;
                row.PayloadProtected = null;
            }
            catch (Exception ex) when (ex is IOException or SocketException or TimeoutException or ParseException
                or AuthenticationException or CommandException or ProtocolException
                or ServiceNotConnectedException or ServiceNotAuthenticatedException or SslHandshakeException)
            {
                row.Attempts++;
                if (row.Attempts > MaxRetries)
                {
                    row.FailedUtc = now;
                    row.PayloadProtected = null;
                }
                else
                {
                    row.NextAttemptUtc = now.AddMinutes(Math.Pow(2, row.Attempts - 1));
                }

                // The exception text can contain addresses, so only its type is logged (REQ-SEC-5).
                logger.LogWarning("Email {MessageId} attempt {Attempt} failed: {Error}", row.Id, row.Attempts, ex.GetType().Name);
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
