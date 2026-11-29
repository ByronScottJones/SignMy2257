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

public sealed record ParticipationItem(Guid Id, string Label, ParticipationState State, DateTime? LinkExpiresUtc, bool LinkExpired);

public sealed record ParticipationList(
    string ProductionTitle, bool CanManage, bool Archived, IReadOnlyList<ParticipationItem> Items)
{
    /// <summary>The user may delete a performer and their records.</summary>
    public bool CanDelete { get; init; }

    /// <summary>The primary producer is suspended, so no link can be issued.</summary>
    public bool Suspended { get; init; }
}

/// <summary>The link is only ever available here: the database keeps its hash.</summary>
public sealed record InvitationResult(Result Result, string? Link = null);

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
        var now = time.GetUtcNow().UtcDateTime;
        return new ParticipationList(
            production.Details.Title,
            production.CanEdit,
            production.Archived,
            participations.Select(p =>
            {
                DateTime? expires = live.TryGetValue(p.Id, out var value) ? value : null;
                return new ParticipationItem(p.Id, Label(p), p.State, expires, expires <= now);
            }).ToList())
        {
            CanDelete = production.CanDelete,
            Suspended = production.Suspended,
        };
    }

    /// <summary>Adds a performer to a production and returns their invitation link.</summary>
    public async Task<InvitationResult> CreateAsync(
        Guid userId, Guid productionId, string label, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var (production, refused) = await ManageAsync(userId, productionId, cancellationToken).ConfigureAwait(false);
        if (production is null)
        {
            return new(refused!);
        }

        if (await db.IsProductionSuspendedAsync(productionId, cancellationToken).ConfigureAwait(false))
        {
            return new(Result.Invalid("Label", CompanyService.SuspendedMessage));
        }

        label = TextRules.Normalize(label);
        var errors = new List<ValidationError>();
        TextRules.Check(errors, "Label", "Performer reference", label, 1, 200);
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
        db.Participations.Add(new Participation
        {
            Id = id,
            ProductionId = productionId,
            LabelProtected = cipher.Protect(label, LabelContext(id)),
            State = ParticipationState.Invited,
            CreatedUtc = time.GetUtcNow().UtcDateTime,
        });
        var link = AddInvitation(id);
        audit.Add(userId, "invitation.created", nameof(Participation), id);
        await SaveAsync(production, transaction, cancellationToken).ConfigureAwait(false);
        return new(Result.Ok(id), link);
    }

    /// <summary>
    /// Replaces the link of a performer who has not submitted, or has been asked to submit again; older links
    /// stop working.
    /// </summary>
    public Task<InvitationResult> ReissueAsync(
        Guid userId, Guid productionId, Guid participationId, CancellationToken cancellationToken) =>
        ChangeAsync(userId, productionId, participationId, "invitation.reissued", p => AddInvitation(p.Id), true, cancellationToken);

    public Task<InvitationResult> RevokeAsync(
        Guid userId, Guid productionId, Guid participationId, CancellationToken cancellationToken) =>
        ChangeAsync(userId, productionId, participationId, "invitation.revoked", p =>
        {
            p.State = ParticipationState.Revoked;
            return null;
        }, false, cancellationToken);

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
        var orgs = await db.ProductionProducers.Where(p => p.ProductionId == found.Id)
            .OrderBy(p => p.Role)
            .Join(db.ProducerOrgs, p => p.OrgId, o => o.Id, (p, o) => o)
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
        string action,
        Func<Participation, string?> change,
        bool issuesLink,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var (production, refused) = await ManageAsync(userId, productionId, cancellationToken).ConfigureAwait(false);
        if (production is null)
        {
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
        var link = change(participation);
        audit.Add(userId, action, nameof(Participation), participationId);
        await SaveAsync(production, transaction, cancellationToken).ConfigureAwait(false);
        foreach (var image in staged)
        {
            files.Delete(image.FileId);
            files.Delete(image.SourceFileId);
        }

        return new(Result.Ok(participationId), link);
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

    internal string AddInvitation(Guid participationId)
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
        });
        return $"{options.Value.PublicBaseUrl?.TrimEnd('/')}/invite/{token}";
    }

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
}
