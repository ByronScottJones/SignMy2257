using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Email;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Security;

namespace SignMy2257.Infrastructure.Productions;

/// <summary>
/// The messages a producer causes: invitations, reminders, and completion notices. None holds performer data
/// (REQ-MSG-4). Call these inside the transaction that performs the action, so that limits are checked with it.
/// </summary>
public sealed class PerformerMailer(
    AppDbContext db, EnvelopeCipher cipher, Outbox outbox, SuppressionService suppressions, PlanService plans,
    TimeProvider time)
{
    private const string StillCopy = "You can still copy the invitation link.";

    /// <summary>
    /// Queues the email carrying a performer's link. Returns why nothing was queued, or null. The link works
    /// either way (REQ-MSG-2).
    /// </summary>
    internal async Task<string?> SendLinkAsync(
        Participation participation, string kind, string link, DateTime expiresUtc, CancellationToken cancellationToken)
    {
        var address = Address(participation)
            ?? throw new InvalidOperationException("The participation has no address.");
        var company = await PrimaryAsync(participation.ProductionId, cancellationToken).ConfigureAwait(false);
        if (await suppressions.IsBlockedAsync(address, cancellationToken).ConfigureAwait(false))
        {
            return $"That address has opted out of messages, so nothing was emailed. {StillCopy}";
        }

        var recipient = suppressions.AddressKey(address);
        var since = time.GetUtcNow().UtcDateTime - MessagePolicy.RecipientWindow;
        // Counted across all companies: the limit protects the recipient.
        var recent = await db.Outbox.CountAsync(m => m.RecipientHash == recipient && m.CreatedUtc > since
            && (m.SentUtc != null || m.WithheldUtc == null), cancellationToken).ConfigureAwait(false);
        if (recent >= MessagePolicy.RecipientLimit)
        {
            return $"That address has had {MessagePolicy.RecipientLimit} invitations or reminders in 24 hours, "
                + $"so nothing was emailed. {StillCopy}";
        }

        if (await plans.RefuseEmailAsync(company.Id, cancellationToken).ConfigureAwait(false) is { } full)
        {
            return $"{full} {StillCopy}";
        }

        var expires = expiresUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        var reminder = kind == MessagePolicy.Reminder;
        participation.MessageId = outbox.Add(kind, new EmailMessage(
            address,
            reminder ? $"Reminder: {company.Name} asks you to complete a form" : $"{company.Name} invites you to complete a form",
            $"{company.Name} asks you to complete a form on SignMy2257:\n{link}\n\n"
            + $"The link works once and expires on {expires} UTC."), company.Id);
        return null;
    }

    /// <summary>
    /// Tells the member who issued a link that a form was submitted, and nothing more (REQ-MSG-10). Nothing is
    /// sent if they have left the company or its monthly limit is reached.
    /// </summary>
    internal async Task NotifySubmittedAsync(Guid productionId, Guid memberId, CancellationToken cancellationToken)
    {
        var company = await PrimaryAsync(productionId, cancellationToken).ConfigureAwait(false);
        var address = await db.OrgMembers.Where(m => m.OrgId == company.Id && m.UserId == memberId)
            .Join(db.Users, m => m.UserId, u => u.Id, (m, u) => u.Email)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (address is null
            || await plans.RefuseEmailAsync(company.Id, cancellationToken).ConfigureAwait(false) is not null)
        {
            return;
        }

        outbox.Add(MessagePolicy.Completion, new EmailMessage(
            address, "A form was submitted on SignMy2257", "A performer form was submitted."), company.Id);
    }

    internal string? Address(Participation participation) => participation.EmailProtected is { } stored
        ? cipher.Unprotect(stored, Context(participation.Id))
        : null;

    internal void SetAddress(Participation participation, string address) =>
        participation.EmailProtected = cipher.Protect(address, Context(participation.Id));

    private static string Context(Guid id) => $"participation:{id:D}:email";

    private Task<Company> PrimaryAsync(Guid productionId, CancellationToken cancellationToken) =>
        db.ProductionProducers.Where(p => p.ProductionId == productionId && p.Role == ProducerRole.Primary)
            .Join(db.ProducerOrgs, p => p.OrgId, o => o.Id, (p, o) => new Company(o.Id, o.LegalName))
            .SingleAsync(cancellationToken);

    private sealed record Company(Guid Id, string Name);
}
