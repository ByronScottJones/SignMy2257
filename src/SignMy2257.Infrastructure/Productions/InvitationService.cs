using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Security;
using SignMy2257.Infrastructure.Storage;

namespace SignMy2257.Infrastructure.Productions;

/// <summary>What became of the email carrying a performer's current link.</summary>
public enum EmailStatus
{
    Waiting,
    Sent,
    Failed,
    NotSent,
}

public sealed record ParticipationItem(
    Guid Id, string Label, ParticipationState State, DateTime? LinkExpiresUtc, bool LinkExpired)
{
    /// <summary>An address is held, so a reminder can be emailed.</summary>
    public bool CanRemind { get; init; }

    public EmailStatus? Email { get; init; }
}

public sealed record ParticipationList(
    string ProductionTitle, bool CanManage, bool Archived, IReadOnlyList<ParticipationItem> Items)
{
    /// <summary>The user may delete a performer and their records.</summary>
    public bool CanDelete { get; init; }

    /// <summary>The primary producer is suspended, so no link can be issued.</summary>
    public bool Suspended { get; init; }
}

/// <summary>The link is only ever available here: the database keeps its hash.</summary>
/// <param name="EmailRefusal">Why a requested email was not queued.</param>
/// <param name="Emailed">The link was queued for email.</param>
public sealed record InvitationResult(
    Result Result, string? Link = null, bool Emailed = false, string? EmailRefusal = null);

/// <summary>What the holder of a live invitation is shown (REQ-PERF-8).</summary>
public sealed record OpenInvitation(
    ProductionDetails Production, IReadOnlyList<CompanyDetails> Producers, string? ResubmissionReason = null);

public sealed class InvitationService(
    AppDbContext db,
    EnvelopeCipher cipher,
    AuditLog audit,
    ProductionService productions,
    CompanyService companies,
    PlanService plans,
    EncryptedFileStore files,
    PerformerMailer mailer,
    TimeProvider time,
    IOptions<SignMyOptions> options)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(14);

    public async Task<ParticipationList?> ListAsync(Guid userId, Guid productionId, CancellationToken cancellationToken)
    {
        if (await productions.GetAsync(userId, productionId, cancellationToken).ConfigureAwait(false) is not { } production)
        {
            return null;
        }

        var participations = await db.Participations.AsNoTracking()
            .Where(p => p.ProductionId == productionId)
            .OrderBy(p => p.CreatedUtc)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var ids = participations.Select(p => p.Id).ToList();
        var live = await db.Invitations.AsNoTracking()
            .Where(i => ids.Contains(i.ParticipationId) && i.RevokedUtc == null && i.UsedUtc == null)
            .ToDictionaryAsync(i => i.ParticipationId, i => i.ExpiresUtc, cancellationToken).ConfigureAwait(false);
        // The filter keeps rows with a message only.
        var messageIds = participations.Where(p => p.MessageId != null).Select(p => p.MessageId!.Value).ToList();
        var messages = await db.Outbox.AsNoTracking().Where(m => messageIds.Contains(m.Id))
            .ToDictionaryAsync(m => m.Id, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow().UtcDateTime;
        return new ParticipationList(
            production.Details.Title,
            production.CanEdit,
            production.Archived,
            participations.Select(p =>
            {
                DateTime? expires = live.TryGetValue(p.Id, out var value) ? value : null;
                var open = p.State is ParticipationState.Invited or ParticipationState.Rejected;
                return new ParticipationItem(p.Id, Label(p), p.State, expires, expires <= now)
                {
                    CanRemind = open && p.EmailProtected != null,
                    Email = open && p.MessageId is { } id && messages.TryGetValue(id, out var message)
                        ? Status(message)
                        : null,
                };
            }).ToList())
        {
            CanDelete = production.CanDelete,
            Suspended = production.Suspended,
        };
    }

    /// <summary>
    /// Adds a performer to a production and returns their invitation link, emailing it if an address is given.
    /// </summary>
    public async Task<InvitationResult> CreateAsync(
        Guid userId, Guid productionId, string label, string? email, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var (production, refused) = await ManageAsync(userId, productionId, cancellationToken).ConfigureAwait(false);
        if (production is null)
        {
            // There is a refusal whenever there is no production.
            return new(refused!);
        }

        if (await db.IsProductionSuspendedAsync(productionId, cancellationToken).ConfigureAwait(false))
        {
            return new(Result.Invalid("Label", CompanyService.SuspendedMessage));
        }

        label = TextRules.Normalize(label);
        var errors = new List<ValidationError>();
        TextRules.Check(errors, "Label", "Performer reference", label, 1, 200);
        var address = CheckAddress(errors, email);
        if (errors.Count > 0)
        {
            return new(Result.Invalid(errors));
        }

        // One invitation per performer per production; this also stops a resubmitted form adding a second.
        var open = await db.Participations
            .Where(p => p.ProductionId == productionId && p.State != ParticipationState.Revoked)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (open.Any(p => string.Equals(Label(p), label, StringComparison.OrdinalIgnoreCase)))
        {
            return new(Result.Invalid("Label", "That performer is already listed. Use New link beside the name."));
        }

        if ((await plans.RefusePerformerAsync(productionId, cancellationToken).ConfigureAwait(false)
                ?? await plans.RefuseProductionStorageAsync(productionId, cancellationToken).ConfigureAwait(false)) is { } full)
        {
            return new(Result.Invalid("Label", $"{full} Nobody can be invited."));
        }

        var id = Guid.NewGuid();
        var participation = new Participation
        {
            Id = id,
            ProductionId = productionId,
            LabelProtected = cipher.Protect(label, LabelContext(id)),
            State = ParticipationState.Invited,
            CreatedUtc = time.GetUtcNow().UtcDateTime,
        };
        db.Participations.Add(participation);
        var (link, expires) = AddInvitation(id, userId);
        var refusal = address is null
            ? null
            : await EmailAsync(participation, userId, address, MessagePolicy.Invitation, link, expires, cancellationToken)
                .ConfigureAwait(false);
        audit.Add(userId, "invitation.created", nameof(Participation), id);
        await SaveAsync(production, transaction, cancellationToken).ConfigureAwait(false);
        return new(Result.Ok(id), link, address is not null && refusal is null, refusal);
    }

    /// <summary>Stores the address and queues the link. Returns why nothing was queued, or null.</summary>
    internal Task<string?> EmailAsync(
        Participation participation, Guid memberId, string address, string kind, string link, DateTime expiresUtc,
        CancellationToken cancellationToken)
    {
        mailer.SetAddress(participation, address);
        return mailer.SendLinkAsync(participation, memberId, kind, link, expiresUtc, cancellationToken);
    }

    /// <summary>An optional performer address: trimmed, or null when none was entered.</summary>
    internal static string? CheckAddress(List<ValidationError> errors, string? email)
    {
        var address = email?.Trim() ?? string.Empty;
        if (address.Length == 0)
        {
            return null;
        }

        if (!MessagePolicy.IsAddress(address))
        {
            errors.Add(new("Email", "Enter a valid email address, or leave it empty."));
        }

        return address;
    }

    /// <summary>
    /// Replaces the link of a performer who has not submitted, or has been asked to submit again; older links
    /// stop working.
    /// </summary>
    public Task<InvitationResult> ReissueAsync(
        Guid userId, Guid productionId, Guid participationId, CancellationToken cancellationToken) =>
        ChangeAsync(userId, productionId, participationId, LinkChange.Reissue, cancellationToken);

    /// <summary>
    /// Emails a new link to the stored address (REQ-MSG-9). Links are not kept, so the old one stops working,
    /// whether or not the email can be sent.
    /// </summary>
    public Task<InvitationResult> RemindAsync(
        Guid userId, Guid productionId, Guid participationId, CancellationToken cancellationToken) =>
        ChangeAsync(userId, productionId, participationId, LinkChange.Remind, cancellationToken);

    public Task<InvitationResult> RevokeAsync(
        Guid userId, Guid productionId, Guid participationId, CancellationToken cancellationToken) =>
        ChangeAsync(userId, productionId, participationId, LinkChange.Revoke, cancellationToken);

    /// <summary>The invitation behind a token, or null when it is unknown, expired, used, revoked, archived, or of a closing or suspended company.</summary>
    public async Task<OpenInvitation?> OpenAsync(string token, CancellationToken cancellationToken)
    {
        if (await FindOpenAsync(token, cancellationToken).ConfigureAwait(false) is not var (participationId, found))
        {
            return null;
        }

        // Present only while the performer has been asked to submit again.
        var latest = await db.Submissions.AsNoTracking().Where(s => s.ParticipationId == participationId)
            .OrderByDescending(s => s.Version).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var current = await CurrentAsync(found, cancellationToken).ConfigureAwait(false);
        return latest?.RejectionReasonProtected is { } reason
            ? current with { ResubmissionReason = cipher.Unprotect(reason, ReviewService.ReasonContext(latest.Id)) }
            : current;
    }

    /// <summary>The production and producer details as they are now.</summary>
    internal async Task<OpenInvitation> CurrentAsync(Production found, CancellationToken cancellationToken)
    {
        var details = await productions.DetailsAsync(found, cancellationToken).ConfigureAwait(false);
        // The primary comes first; the order of the rest must not change between a preview and its signature.
        var orgs = await db.ProductionProducers.Where(p => p.ProductionId == found.Id)
            .Join(db.ProducerOrgs, p => p.OrgId, o => o.Id, (p, o) => new { p.Role, Org = o })
            .OrderBy(x => x.Role).ThenBy(x => x.Org.LegalName).ThenBy(x => x.Org.Id)
            .Select(x => x.Org)
            .AsNoTracking()
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new OpenInvitation(details, orgs.Select(companies.Details).ToList());
    }

    /// <summary>The participation and production a token currently opens.</summary>
    internal async Task<(Guid ParticipationId, Production Production)?> FindOpenAsync(
        string token, CancellationToken cancellationToken)
    {
        var hash = Hash(token ?? string.Empty);
        var now = time.GetUtcNow().UtcDateTime;
        var found = await db.Invitations.AsNoTracking()
            .Where(i => i.TokenHash == hash && i.RevokedUtc == null && i.UsedUtc == null && i.ExpiresUtc > now)
            .Join(db.Participations.Where(p =>
                    p.State == ParticipationState.Invited || p.State == ParticipationState.Rejected),
                i => i.ParticipationId, p => p.Id, (i, p) => new { ParticipationId = p.Id, p.ProductionId })
            .Join(db.Productions.AsNoTracking().Where(p => p.ArchivedUtc == null
                    && !db.ProductionProducers.Any(o => o.ProductionId == p.Id && o.Role == ProducerRole.Primary
                        && (db.CompanyClosures.Any(c => c.OrgId == o.OrgId)
                            || db.ProducerOrgs.Any(c => c.Id == o.OrgId && c.SuspendedUtc != null)))),
                x => x.ProductionId, p => p.Id, (x, p) => new { x.ParticipationId, Production = p })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return found is null ? null : (found.ParticipationId, found.Production);
    }

    private async Task<InvitationResult> ChangeAsync(
        Guid userId,
        Guid productionId,
        Guid participationId,
        LinkChange change,
        CancellationToken cancellationToken)
    {
        var issuesLink = change != LinkChange.Revoke;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var (production, refused) = await ManageAsync(userId, productionId, cancellationToken).ConfigureAwait(false);
        if (production is null)
        {
            // There is a refusal whenever there is no production.
            return new(refused!);
        }

        if (issuesLink && await db.IsProductionSuspendedAsync(productionId, cancellationToken).ConfigureAwait(false))
        {
            return new(Result.Invalid("Label", CompanyService.SuspendedMessage));
        }

        // The participation must belong to this production.
        var participation = await db.Participations
            .SingleOrDefaultAsync(p => p.Id == participationId && p.ProductionId == productionId, cancellationToken)
            .ConfigureAwait(false);
        if (participation is null)
        {
            return new(Result.NotFound);
        }

        if (participation.State is not (ParticipationState.Invited or ParticipationState.Rejected))
        {
            return new(Result.Invalid("Label", "That invitation can no longer be changed."));
        }

        if (change == LinkChange.Remind && participation.EmailProtected is null)
        {
            return new(Result.Invalid("Label", "No email address is held for that performer."));
        }

        if (issuesLink
            && await plans.RefuseProductionStorageAsync(productionId, cancellationToken).ConfigureAwait(false) is { } full)
        {
            return new(Result.Invalid("Label", $"{full} No new link can be created."));
        }

        var now = time.GetUtcNow().UtcDateTime;
        await db.Invitations.Where(i => i.ParticipationId == participationId && i.RevokedUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.RevokedUtc, now), cancellationToken).ConfigureAwait(false);
        // Whoever held the old link may have uploaded images, so a new or revoked link starts empty.
        var staged = await db.StagedImages.Where(i => i.ParticipationId == participationId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        db.StagedImages.RemoveRange(staged);
        db.StagedDetails.RemoveRange(await db.StagedDetails.Where(d => d.ParticipationId == participationId)
            .ToListAsync(cancellationToken).ConfigureAwait(false));
        // An email still waiting carries the old link, so it is no longer wanted.
        participation.MessageId = null;
        string? link = null;
        string? refusal = null;
        if (change == LinkChange.Revoke)
        {
            participation.State = ParticipationState.Revoked;
            participation.EmailProtected = null;
        }
        else
        {
            var issued = AddInvitation(participationId, userId);
            link = issued.Link;
            if (change == LinkChange.Remind)
            {
                refusal = await mailer.SendLinkAsync(
                    participation, userId, MessagePolicy.Reminder, issued.Link, issued.ExpiresUtc, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        var action = change switch
        {
            LinkChange.Revoke => "invitation.revoked",
            LinkChange.Remind => "invitation.reminded",
            _ => "invitation.reissued",
        };
        audit.Add(userId, action, nameof(Participation), participationId);
        await SaveAsync(production, transaction, cancellationToken).ConfigureAwait(false);
        foreach (var image in staged)
        {
            files.Delete(image.FileId);
            files.Delete(image.SourceFileId);
        }

        return new(Result.Ok(participationId), link, change == LinkChange.Remind && refusal is null, refusal);
    }

    /// <summary>The production when the user may change its invitations, otherwise the refusal.</summary>
    internal async Task<(Production?, Result?)> ManageAsync(Guid userId, Guid productionId, CancellationToken cancellationToken)
    {
        if (await productions.GetAsync(userId, productionId, cancellationToken).ConfigureAwait(false) is not { CanEdit: true })
        {
            return (null, Result.NotFound);
        }

        var production = await db.Productions.SingleAsync(p => p.Id == productionId, cancellationToken).ConfigureAwait(false);
        return production.ArchivedUtc is null
            ? (production, null)
            : (null, Result.Invalid("Label", "Restore the production before changing invitations."));
    }

    internal (string Link, DateTime ExpiresUtc) AddInvitation(Guid participationId, Guid issuedByUserId)
    {
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var now = time.GetUtcNow().UtcDateTime;
        db.Invitations.Add(new Invitation
        {
            Id = Guid.NewGuid(),
            ParticipationId = participationId,
            TokenHash = Hash(token),
            CreatedUtc = now,
            ExpiresUtc = now + Lifetime,
            IssuedByUserId = issuedByUserId,
        });
        return ($"{options.Value.PublicBaseUrl?.TrimEnd('/')}/invite/{token}", now + Lifetime);
    }

    private static EmailStatus Status(OutboxMessage message) =>
        message.SentUtc != null ? EmailStatus.Sent
        : message.FailedUtc != null ? EmailStatus.Failed
        : message.WithheldUtc != null ? EmailStatus.NotSent
        : EmailStatus.Waiting;

    private async Task SaveAsync(
        Production production,
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        // Invitations and revocations restart the retention period (REQ-DATA-2).
        production.LastUpdateUtc = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    internal string Label(Participation participation) =>
        cipher.Unprotect(participation.LabelProtected, LabelContext(participation.Id));

    private static string LabelContext(Guid id) => $"participation:{id:D}:label";

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private enum LinkChange
    {
        Reissue,
        Remind,
        Revoke,
    }
}
