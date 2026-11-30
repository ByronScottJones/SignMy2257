using System.Net.Sockets;
using System.Text.Json;
using MailKit;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Security;

namespace SignMy2257.Infrastructure.Email;

/// <summary>
/// Queues email in the database so that delivery survives a restart. The rows are also the message log:
/// they keep the company, kind, times, and outcome after the content is gone (REQ-MSG-5).
/// </summary>
public sealed class Outbox(
    AppDbContext db, EnvelopeCipher cipher, SuppressionService suppressions, TimeProvider time,
    IOptions<SignMyOptions> options)
{
    /// <summary>
    /// Adds the message to the caller's unit of work and returns its identifier. A message its recipient can
    /// refuse gets the opt-out link.
    /// </summary>
    public Guid Add(string kind, EmailMessage message, Guid? orgId = null)
    {
        var recipient = kind is MessagePolicy.Invitation or MessagePolicy.Reminder
            ? suppressions.AddressKey(message.To)
            : null;
        if (MessagePolicy.CanOptOut(kind))
        {
            message = message with { Body = WithOptOut(message.Body, message.To) };
        }

        var id = Guid.NewGuid();
        var now = time.GetUtcNow().UtcDateTime;
        db.Outbox.Add(new OutboxMessage
        {
            Id = id,
            Kind = kind,
            OrgId = orgId,
            RecipientHash = recipient,
            PayloadProtected = cipher.Protect(JsonSerializer.Serialize(message), Context(id)),
            CreatedUtc = now,
            NextAttemptUtc = now,
        });
        return id;
    }

    /// <summary>One email holding the items of several waiting messages to an address (REQ-MSG-12).</summary>
    internal EmailMessage Combine(string address, IReadOnlyList<(string Kind, EmailMessage Message)> waiting)
    {
        // Only messages with an item are held for a combined email.
        var parts = waiting.Where(w => w.Kind != MessagePolicy.Completion).Select(w => w.Message.Item!).ToList();
        var submitted = waiting.Count - parts.Count;
        if (submitted > 0)
        {
            // A completion notice says only that a form was submitted (REQ-MSG-10).
            parts.Add(submitted == 1
                ? "A performer form was submitted."
                : $"{submitted} performer forms were submitted.");
        }

        return new EmailMessage(
            address, "Your daily SignMy2257 messages", WithOptOut(string.Join("\n\n", parts), address));
    }

    private string WithOptOut(string body, string address)
    {
        var link = $"{options.Value.PublicBaseUrl?.TrimEnd('/')}/opt-out/{suppressions.Token(address)}";
        return $"{body}\n\nTo stop optional messages from SignMy2257 to this address, open:\n{link}";
    }

    /// <summary>Stops a message that has not finished from being sent. It stays in the log as withheld.</summary>
    public void Withhold(OutboxMessage row)
    {
        if (row.SentUtc is null && row.FailedUtc is null && row.WithheldUtc is null)
        {
            row.WithheldUtc = time.GetUtcNow().UtcDateTime;
            row.PayloadProtected = null;
        }
    }

    public EmailMessage Open(OutboxMessage row) =>
        JsonSerializer.Deserialize<EmailMessage>(cipher.Unprotect(
            row.PayloadProtected ?? throw new InvalidOperationException("The message has no payload."), Context(row.Id)))
        ?? throw new InvalidOperationException("The message payload is empty.");

    private static string Context(Guid id) => $"outbox:{id:D}";
}

/// <summary>Sends due messages, retrying a failure up to five times with exponential backoff.</summary>
public sealed class OutboxProcessor(
    AppDbContext db, Outbox outbox, SuppressionService suppressions, DigestService digests, IEmailSender sender,
    TimeProvider time, ILogger<OutboxProcessor> logger)
{
    public const int MaxRetries = 5;

    public async Task ProcessDueAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;
        // The recipient's hash is needed only to count the last 24 hours.
        var old = now - MessagePolicy.RecipientWindow;
        await db.Outbox.Where(m => m.RecipientHash != null && m.CreatedUtc <= old)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.RecipientHash, (string?)null), cancellationToken)
            .ConfigureAwait(false);
        var forgotten = now - MessagePolicy.RefusalKept;
        await db.EmailRefusals.Where(r => r.Utc <= forgotten).ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);
        await SendCombinedAsync(now, cancellationToken).ConfigureAwait(false);
        var due = await db.Outbox
            .Where(m => m.DigestUserId == null && m.SentUtc == null && m.FailedUtc == null && m.WithheldUtc == null
                && m.NextAttemptUtc <= now)
            .OrderBy(m => m.NextAttemptUtc)
            .Take(20)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var row in due)
        {
            var message = outbox.Open(row);
            if (!await AllowedAsync(row, message, cancellationToken).ConfigureAwait(false))
            {
                outbox.Withhold(row);
            }
            else if (message.Item is not null
                && await digests.ForAddressAsync(message.To, cancellationToken).ConfigureAwait(false) is { } digest)
            {
                // Held for the recipient's combined email, where it is checked again.
                row.DigestUserId = digest.UserId;
                row.NextAttemptUtc = digest.NextUtc;
            }
            else
            {
                await SendAsync(message, [row], now, cancellationToken).ConfigureAwait(false);
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Sends each combined daily email that is due, with everything waiting for it.</summary>
    private async Task SendCombinedAsync(DateTime now, CancellationToken cancellationToken)
    {
        var held = await db.Outbox
            .Where(m => m.DigestUserId != null && m.SentUtc == null && m.FailedUtc == null && m.WithheldUtc == null
                && m.NextAttemptUtc <= now)
            .OrderBy(m => m.CreatedUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var group in held.GroupBy(m => m.DigestUserId))
        {
            var waiting = new List<(OutboxMessage Row, EmailMessage Message)>();
            foreach (var row in group)
            {
                var message = outbox.Open(row);
                if (!await AllowedAsync(row, message, cancellationToken).ConfigureAwait(false))
                {
                    outbox.Withhold(row);
                }
                else if ((await digests.ForAddressAsync(message.To, cancellationToken).ConfigureAwait(false))?.UserId
                    != row.DigestUserId)
                {
                    // The account is gone or the address is no longer its own, so the message goes by itself.
                    row.DigestUserId = null;
                }
                else
                {
                    waiting.Add((row, message));
                }
            }

            if (waiting.Count > 0)
            {
                await SendAsync(
                    outbox.Combine(waiting[0].Message.To, waiting.Select(w => (w.Row.Kind, w.Message)).ToList()),
                    waiting.Select(w => w.Row).ToList(), now, cancellationToken).ConfigureAwait(false);
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    // Checked at the time of sending, so a block also stops what is already waiting.
    private async Task<bool> AllowedAsync(OutboxMessage row, EmailMessage message, CancellationToken cancellationToken) =>
        !(MessagePolicy.CanOptOut(row.Kind)
            && await suppressions.IsBlockedAsync(message.To, cancellationToken).ConfigureAwait(false))
        && await StillAppliesAsync(row, cancellationToken).ConfigureAwait(false);

    /// <summary>Sends one email and records the outcome on every queued message it carries.</summary>
    private async Task SendAsync(
        EmailMessage message, IReadOnlyList<OutboxMessage> rows, DateTime now, CancellationToken cancellationToken)
    {
        try
        {
            await sender.SendAsync(message, cancellationToken).ConfigureAwait(false);
            var sent = time.GetUtcNow().UtcDateTime;
            foreach (var row in rows)
            {
                row.SentUtc = sent;
                row.PayloadProtected = null;
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or TimeoutException or ParseException
            or AuthenticationException or CommandException or ProtocolException
            or ServiceNotConnectedException or ServiceNotAuthenticatedException or SslHandshakeException)
        {
            foreach (var row in rows)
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
        }
    }

    /// <summary>
    /// A producer's message is dropped if the company has since been suspended or marked for closure, and a
    /// message with a link if that link has been replaced, used, revoked, deleted, or archived away.
    /// </summary>
    private async Task<bool> StillAppliesAsync(OutboxMessage row, CancellationToken cancellationToken)
    {
        var coProducer = row.Kind == MessagePolicy.CoProducerInvitation;
        if (!coProducer && !MessagePolicy.ProducerInitiated.Contains(row.Kind))
        {
            return true;
        }

        if (await db.ProducerOrgs.AnyAsync(o => o.Id == row.OrgId
                    && (o.SuspendedUtc != null || db.CompanyClosures.Any(c => c.OrgId == o.Id)), cancellationToken)
                .ConfigureAwait(false))
        {
            return false;
        }

        if (coProducer)
        {
            return await db.CoProducerInvitations.AnyAsync(i => i.MessageId == row.Id
                && i.UsedUtc == null && i.RevokedUtc == null
                && db.Productions.Any(x => x.Id == i.ProductionId && x.ArchivedUtc == null), cancellationToken)
                .ConfigureAwait(false);
        }

        return row.Kind == MessagePolicy.Completion || await db.Participations.AnyAsync(p => p.MessageId == row.Id
            && (p.State == ParticipationState.Invited || p.State == ParticipationState.Rejected)
            && db.Productions.Any(x => x.Id == p.ProductionId && x.ArchivedUtc == null), cancellationToken)
            .ConfigureAwait(false);
    }
}
