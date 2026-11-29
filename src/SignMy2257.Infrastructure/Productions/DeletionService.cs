using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Email;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Security;
using SignMy2257.Infrastructure.Storage;

namespace SignMy2257.Infrastructure.Productions;

/// <summary>What a deletion would remove.</summary>
/// <param name="Label">The performer's reference; null for a whole production and for administrators.</param>
/// <param name="Records">How many signed versions go with it.</param>
public sealed record DeletionTarget(
    Guid ProductionId,
    Guid? ParticipationId,
    Guid PrimaryOrgId,
    string ProductionTitle,
    string? Label,
    int Records,
    bool Archived,
    DateTime DeletionDueUtc)
{
    public Guid Id => ParticipationId ?? ProductionId;

    /// <summary>A whole production is deleted only once archived.</summary>
    public bool Allowed => ParticipationId is not null || Archived;
}

public sealed record AdminProduction(
    Guid Id, string Title, string Company, bool Archived, int Records, DateTime DeletionDueUtc);

/// <summary>A participation as an administrator sees it: no performer data (REQ-ADM-2).</summary>
public sealed record AdminParticipation(Guid Id, ParticipationState State, DateTime CreatedUtc, int Records);

/// <summary>
/// Permanent deletion on request (REQ-DATA-6, REQ-DATA-9), by an owner of the primary producer or by an
/// administrator. The caller states that it is an administrator only after checking the administrator policy.
/// </summary>
public sealed class DeletionService(
    AppDbContext db,
    EncryptedFileStore files,
    AuditLog audit,
    InvitationService invitations,
    Outbox outbox,
    IOptions<SignMyOptions> options)
{
    /// <summary>The deletion the user may make, or null.</summary>
    public async Task<DeletionTarget?> FindAsync(
        Guid userId, Guid productionId, Guid? participationId, bool administrator, CancellationToken cancellationToken)
    {
        var production = await db.Productions.AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == productionId, cancellationToken).ConfigureAwait(false);
        if (production is null)
        {
            return null;
        }

        var primary = await db.ProductionProducers
            .Where(p => p.ProductionId == productionId && p.Role == ProducerRole.Primary)
            .Select(p => p.OrgId).SingleAsync(cancellationToken).ConfigureAwait(false);
        if (!administrator && !await db.OrgMembers
            .AnyAsync(m => m.OrgId == primary && m.UserId == userId && m.Role == OrgRole.Owner, cancellationToken)
            .ConfigureAwait(false))
        {
            return null;
        }

        // Owners cannot change a company that is closing; an administrator still can.
        if (!administrator && await db.IsClosingAsync(primary, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        Participation? participation = null;
        if (participationId is not null)
        {
            participation = await db.Participations.AsNoTracking()
                .SingleOrDefaultAsync(p => p.Id == participationId && p.ProductionId == productionId, cancellationToken)
                .ConfigureAwait(false);
            if (participation is null)
            {
                return null;
            }
        }

        var records = await Submissions(productionId, participationId).CountAsync(cancellationToken).ConfigureAwait(false);
        return new DeletionTarget(
            productionId, participationId, primary, production.Title,
            participation is null || administrator ? null : invitations.Label(participation),
            records, production.ArchivedUtc is not null,
            Retention.DeletionDueUtc(production.LastUpdateUtc, options.Value.RetentionDays));
    }

    /// <summary>
    /// Deletes the rows and then the files, keeping only audit entries. It is not an update, so the rest of a
    /// production keeps its deletion date. The caller must have confirmed the code.
    /// </summary>
    public async Task<Result> DeleteAsync(
        Guid userId, Guid productionId, Guid? participationId, bool administrator, CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> doomed;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            if (await FindAsync(userId, productionId, participationId, administrator, cancellationToken)
                    .ConfigureAwait(false) is not { } target)
            {
                return Result.NotFound;
            }

            if (!target.Allowed)
            {
                return Result.Invalid("Code", "Archive the production before deleting it.");
            }

            doomed = await RemoveAsync(userId, productionId, participationId, cancellationToken).ConfigureAwait(false);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        DeleteFiles(doomed);
        return Result.Ok(participationId ?? productionId);
    }

    /// <summary>
    /// Adds the removal to the caller's transaction and returns the files to delete once it has committed. The
    /// caller must have established that the deletion is allowed. No user means the service itself.
    /// </summary>
    internal async Task<IReadOnlyList<Guid>> RemoveAsync(
        Guid? userId, Guid productionId, Guid? participationId, CancellationToken cancellationToken)
    {
        var participations = db.Participations
            .Where(p => p.ProductionId == productionId && (participationId == null || p.Id == participationId));
        var submissions = Submissions(productionId, participationId);
        var staged = db.StagedImages.Where(i => participations.Any(p => p.Id == i.ParticipationId));
        var doomed = await staged.Select(i => i.SourceFileId).Concat(staged.Select(i => i.FileId))
            .Concat(db.Documents.Where(d => submissions.Any(s => s.Id == d.SubmissionId)).Select(d => d.FileId))
            .Concat(db.GeneratedPdfs.Where(g => submissions.Any(s => s.Id == g.SubmissionId)).Select(g => g.FileId))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        foreach (var id in await submissions.Select(s => s.Id).ToListAsync(cancellationToken).ConfigureAwait(false))
        {
            audit.Add(userId, "submission.deleted", nameof(Submission), id);
        }

        foreach (var id in await participations.Select(p => p.Id).ToListAsync(cancellationToken).ConfigureAwait(false))
        {
            audit.Add(userId, "participation.deleted", nameof(Participation), id);
        }

        // The database removes everything that belongs to the row.
        if (participationId is null)
        {
            // A warning still waiting to be sent would arrive after the production had gone.
            foreach (var warning in await db.Outbox
                .Where(m => db.DeletionWarnings.Any(w => w.ProductionId == productionId && w.MessageId == m.Id))
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            {
                outbox.Withhold(warning);
            }
            audit.Add(userId, "production.deleted", nameof(Production), productionId);
            db.Productions.Remove(await db.Productions.SingleAsync(p => p.Id == productionId, cancellationToken)
                .ConfigureAwait(false));
        }
        else
        {
            db.Participations.Remove(await participations.SingleAsync(cancellationToken).ConfigureAwait(false));
        }

        return doomed;
    }

    internal void DeleteFiles(IReadOnlyList<Guid> doomed)
    {
        foreach (var file in doomed.Distinct())
        {
            files.Delete(file);
        }
    }

    /// <summary>Every production, for an administrator: no performer data (REQ-ADM-2).</summary>
    public async Task<IReadOnlyList<AdminProduction>> ProductionsAsync(CancellationToken cancellationToken)
    {
        var rows = await db.ProductionProducers.Where(p => p.Role == ProducerRole.Primary)
            .Join(db.ProducerOrgs, p => p.OrgId, o => o.Id, (p, o) => new { p.ProductionId, Company = o.LegalName })
            .Join(db.Productions, x => x.ProductionId, p => p.Id, (x, p) => new
            {
                Production = p,
                x.Company,
                Records = db.Submissions.Count(s => db.Participations.Any(
                    a => a.Id == s.ParticipationId && a.ProductionId == p.Id)),
            })
            .AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.OrderBy(r => r.Company, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Production.Title, StringComparer.OrdinalIgnoreCase)
            .Select(r => new AdminProduction(
                r.Production.Id, r.Production.Title, r.Company, r.Production.ArchivedUtc is not null, r.Records,
                Retention.DeletionDueUtc(r.Production.LastUpdateUtc, options.Value.RetentionDays)))
            .ToList();
    }

    public async Task<IReadOnlyList<AdminParticipation>> ParticipationsAsync(
        Guid productionId, CancellationToken cancellationToken) =>
        await db.Participations.AsNoTracking().Where(p => p.ProductionId == productionId)
            .OrderBy(p => p.CreatedUtc)
            .Select(p => new AdminParticipation(
                p.Id, p.State, p.CreatedUtc, db.Submissions.Count(s => s.ParticipationId == p.Id)))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    private IQueryable<Submission> Submissions(Guid productionId, Guid? participationId) =>
        db.Submissions.Where(s => db.Participations.Any(p => p.Id == s.ParticipationId && p.ProductionId == productionId
            && (participationId == null || p.Id == participationId)));
}
