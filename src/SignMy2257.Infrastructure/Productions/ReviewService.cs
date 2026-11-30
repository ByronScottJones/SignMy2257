using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Security;

namespace SignMy2257.Infrastructure.Productions;

/// <summary>Where the newest record of a performer stands.</summary>
public sealed record RecordStatus(bool Reviewed, bool Rejected, bool DetailsChanged, bool HasProblems);

/// <summary>The primary producer's review of records. Producers do not approve them.</summary>
public sealed class ReviewService(
    AppDbContext db,
    EnvelopeCipher cipher,
    AuditLog audit,
    ProductionService productions,
    InvitationService invitations,
    PlanService plans,
    TimeProvider time)
{
    public const int MaxReason = 500;
    private const string ReasonField = "Reason";

    /// <summary>The status of each performer with a record, for any producer company member.</summary>
    public async Task<IReadOnlyDictionary<Guid, RecordStatus>> StatusesAsync(
        Guid userId, Guid productionId, CancellationToken cancellationToken)
    {
        if (await productions.GetAsync(userId, productionId, cancellationToken).ConfigureAwait(false) is null)
        {
            return new Dictionary<Guid, RecordStatus>();
        }

        var production = await db.Productions.AsNoTracking().SingleAsync(p => p.Id == productionId, cancellationToken)
            .ConfigureAwait(false);
        var current = await invitations.CurrentAsync(production, cancellationToken).ConfigureAwait(false);
        var submissions = await db.Submissions.AsNoTracking()
            .Where(s => db.Participations.Any(p => p.Id == s.ParticipationId && p.ProductionId == productionId))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return submissions.GroupBy(s => s.ParticipationId).ToDictionary(g => g.Key, g =>
        {
            // A group holds at least one submission.
            var latest = g.MaxBy(s => s.Version)!;
            if (latest.RejectedUtc is not null)
            {
                // A rejected record is waiting for a new one, so there is nothing more to flag.
                return new RecordStatus(latest.ReviewedUtc is not null, true, false, false);
            }

            var snapshot = SubmissionService.Snapshot(cipher, latest);
            return new RecordStatus(
                latest.ReviewedUtc is not null,
                false,
                Differences(snapshot, current).Count > 0,
                current.Production.OriginalDate is { } date && snapshot.Performer.ProblemsFor(date).Count > 0);
        });
    }

    /// <summary>Records who looked at the newest record, and when (REQ-PROD-5).</summary>
    public async Task<Result> MarkReviewedAsync(
        Guid userId, Guid productionId, Guid participationId, Guid submissionId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var (found, refused) = await CurrentRecordAsync(userId, productionId, participationId, submissionId, cancellationToken)
            .ConfigureAwait(false);
        if (found is not var (production, _, submission))
        {
            // There is a refusal whenever nothing was found.
            return refused!;
        }

        // The first review stands: sending the form again changes nothing.
        if (submission.ReviewedUtc is not null)
        {
            return Result.Ok(submission.Id);
        }

        var now = time.GetUtcNow().UtcDateTime;
        submission.ReviewedUtc = now;
        submission.ReviewedByUserId = userId;
        production.LastUpdateUtc = now;
        audit.Add(userId, "submission.reviewed", nameof(Submission), submission.Id);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok(submission.Id);
    }

    /// <summary>Rejects the newest record and returns a new invitation link (REQ-PERF-7).</summary>
    public async Task<InvitationResult> RequestResubmissionAsync(
        Guid userId,
        Guid productionId,
        Guid participationId,
        Guid submissionId,
        string reason,
        string? email,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var (found, refused) = await CurrentRecordAsync(userId, productionId, participationId, submissionId, cancellationToken)
            .ConfigureAwait(false);
        if (found is not var (production, participation, submission))
        {
            // There is a refusal whenever nothing was found.
            return new(refused!);
        }

        // A resubmission request issues a new link.
        if (await db.IsProductionSuspendedAsync(productionId, cancellationToken).ConfigureAwait(false))
        {
            return new(Result.Invalid(ReasonField, CompanyService.SuspendedMessage));
        }

        if (await plans.RefuseProductionStorageAsync(productionId, cancellationToken).ConfigureAwait(false) is { } full)
        {
            return new(Result.Invalid(ReasonField, $"{full} Resubmission cannot be requested."));
        }

        reason = TextRules.Normalize(reason);
        var errors = new List<ValidationError>();
        TextRules.Check(errors, ReasonField, "Reason", reason, 1, MaxReason);
        var address = InvitationService.CheckAddress(errors, email);
        if (errors.Count > 0)
        {
            return new(Result.Invalid(errors));
        }

        var now = time.GetUtcNow().UtcDateTime;
        submission.RejectedUtc = now;
        submission.RejectedByUserId = userId;
        submission.RejectionReasonProtected = cipher.Protect(reason, ReasonContext(submission.Id));
        participation.State = ParticipationState.Rejected;
        var (link, expires) = invitations.AddInvitation(participation.Id, userId);
        participation.MessageId = null;
        var refusal = address is null
            ? null
            : await invitations.EmailAsync(
                participation, userId, address, MessagePolicy.Invitation, link, expires, cancellationToken).ConfigureAwait(false);
        production.LastUpdateUtc = now;
        audit.Add(userId, "submission.rejected", nameof(Submission), submission.Id);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new(Result.Ok(submission.Id), link, address is not null && refusal is null, refusal);
    }

    /// <summary>Names what differs between what was signed and the details now.</summary>
    internal static IReadOnlyList<string> Differences(SubmissionSnapshot signed, OpenInvitation current)
    {
        var differences = new List<string>();
        if (!Same(signed.Production, current.Production))
        {
            differences.Add("The production details changed.");
        }

        // Co-producers come and go without changing the record: signing covers those added later.
        if (!Same(signed.Producers[0], current.Producers[0]))
        {
            differences.Add("The producer or custodian details changed.");
        }

        return differences;
    }

    internal static string ReasonContext(Guid submissionId) => $"submission:{submissionId:D}:reason";

    private static bool Same<T>(T signed, T current) =>
        JsonSerializer.Serialize(signed) == JsonSerializer.Serialize(current);

    /// <summary>The newest, unrejected record when the user may act on it, otherwise the refusal.</summary>
    private async Task<((Production, Participation, Submission)?, Result?)> CurrentRecordAsync(
        Guid userId, Guid productionId, Guid participationId, Guid submissionId, CancellationToken cancellationToken)
    {
        var (production, refused) = await invitations.ManageAsync(userId, productionId, cancellationToken)
            .ConfigureAwait(false);
        if (production is null)
        {
            return (null, refused);
        }

        var participation = await db.Participations
            .SingleOrDefaultAsync(p => p.Id == participationId && p.ProductionId == productionId, cancellationToken)
            .ConfigureAwait(false);
        var latest = participation is null ? null : await db.Submissions
            .Where(s => s.ParticipationId == participationId)
            .OrderByDescending(s => s.Version).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (participation is null || latest is null)
        {
            return (null, Result.NotFound);
        }

        // The page acted on must still describe the newest record.
        return participation.State == ParticipationState.Submitted && latest.Id == submissionId
            ? ((production, participation, latest), null)
            : (null, Result.Invalid(ReasonField, "This record has changed. Reload the page and check it again."));
    }
}
