using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Storage;

namespace SignMy2257.Infrastructure.Companies;

public sealed record PlanUsage(
    int ActiveProductions, int Members, int PendingInvitations, long StoredBytes, int EmailsThisMonth);

/// <summary>A company's plan today. An empty limit is unlimited.</summary>
public sealed record CompanyPlan(
    PlanTier Tier,
    DateOnly? PaidThrough,
    IReadOnlyDictionary<LimitKind, long?> Limits,
    IReadOnlyDictionary<LimitKind, long?> Overrides,
    PlanUsage Usage);

public sealed record PaymentEntry(
    DateTime CreatedUtc, string Administrator, DateOnly? PaidThrough, int? AmountCents, string Method, string Reference);

/// <summary>
/// Limits, payments, and their enforcement. The <c>Refuse</c> methods return why an action is over a limit, or null;
/// call them inside the transaction that performs the action (REQ-PLAN-6). Administrator methods expect the caller
/// to have authorized the administrator.
/// </summary>
public sealed class PlanService(AppDbContext db, EncryptedFileStore files, AuditLog audit, TimeProvider time)
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<IReadOnlyDictionary<(PlanTier Tier, LimitKind Kind), long?>> TierLimitsAsync(
        CancellationToken cancellationToken)
    {
        var saved = await db.PlanLimits.AsNoTracking()
            .ToDictionaryAsync(l => (l.Tier, l.Kind), l => l.Value, cancellationToken).ConfigureAwait(false);
        return (from tier in Enum.GetValues<PlanTier>()
                from kind in Enum.GetValues<LimitKind>()
                select (tier, kind))
            .ToDictionary(k => k, k => saved.TryGetValue(k, out var value) ? value : Plans.Default(k.tier, k.kind));
    }

    /// <summary>Saves both tiers' limits. Every limit must be present; nothing is saved if one is invalid.</summary>
    public async Task<Result> SetTierLimitsAsync(
        Guid adminId, IReadOnlyDictionary<(PlanTier Tier, LimitKind Kind), string?> values,
        CancellationToken cancellationToken)
    {
        var errors = new List<ValidationError>();
        var parsed = new Dictionary<(PlanTier, LimitKind), long?>();
        foreach (var tier in Enum.GetValues<PlanTier>())
        {
            foreach (var kind in Enum.GetValues<LimitKind>())
            {
                if (!values.TryGetValue((tier, kind), out var text) || !Plans.TryParseLimit(text, out var value))
                {
                    errors.Add(new($"{tier}_{kind}", LimitError($"{tier} plan, {Plans.Name(kind)}")));
                    continue;
                }

                parsed[(tier, kind)] = value;
            }
        }

        if (errors.Count > 0)
        {
            return Result.Invalid(errors);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await db.PlanLimits.ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var ((tier, kind), value) in parsed)
        {
            if (rows.SingleOrDefault(r => r.Tier == tier && r.Kind == kind) is { } row)
            {
                row.Value = value;
            }
            else
            {
                db.PlanLimits.Add(new PlanLimit { Tier = tier, Kind = kind, Value = value });
            }
        }

        audit.Add(adminId, "plan-limits.updated", nameof(PlanLimit), Guid.Empty);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok(Guid.Empty);
    }

    public async Task<CompanyPlan> GetAsync(Guid orgId, CancellationToken cancellationToken)
    {
        var paidThrough = await PaidThroughAsync(orgId, cancellationToken).ConfigureAwait(false);
        var tier = Plans.Tier(paidThrough, Now);
        var overrides = await db.OrgLimitOverrides.AsNoTracking().Where(l => l.OrgId == orgId)
            .ToDictionaryAsync(l => l.Kind, l => l.Value, cancellationToken).ConfigureAwait(false);
        var tiers = await TierLimitsAsync(cancellationToken).ConfigureAwait(false);
        var limits = Enum.GetValues<LimitKind>()
            .ToDictionary(k => k, k => overrides.TryGetValue(k, out var value) ? value : tiers[(tier, k)]);
        var now = Now;
        var usage = new PlanUsage(
            await ActiveProductionsAsync(orgId, cancellationToken).ConfigureAwait(false),
            await db.OrgMembers.CountAsync(m => m.OrgId == orgId, cancellationToken).ConfigureAwait(false),
            await Pending(orgId, now).Select(i => i.NormalizedEmail).Distinct().CountAsync(cancellationToken)
                .ConfigureAwait(false),
            await StoredBytesAsync(orgId, cancellationToken).ConfigureAwait(false),
            await EmailsThisMonthAsync(orgId, cancellationToken).ConfigureAwait(false));
        return new CompanyPlan(tier, paidThrough, limits, overrides, usage);
    }

    public async Task<IReadOnlyList<PaymentEntry>> HistoryAsync(Guid orgId, CancellationToken cancellationToken)
    {
        var rows = await db.Entitlements.AsNoTracking().Where(e => e.OrgId == orgId).OrderByDescending(e => e.Id)
            .Select(e => new
            {
                Entry = e,
                Administrator = db.Users.Where(u => u.Id == e.AdminUserId).Select(u => u.Email).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(r => new PaymentEntry(
            r.Entry.CreatedUtc, r.Administrator ?? "a former administrator", r.Entry.PaidThrough, r.Entry.AmountCents,
            r.Entry.Method, r.Entry.Reference)).ToList();
    }

    /// <summary>Records that a company is paid through a date, as a new history entry (REQ-PLAN-3).</summary>
    public async Task<Result> MarkPaidAsync(
        Guid adminId, Guid orgId, string? paidThrough, string? amount, string? method, string? reference,
        CancellationToken cancellationToken)
    {
        var errors = new List<ValidationError>();
        if (!Plans.TryParsePaidThrough(paidThrough, DateOnly.FromDateTime(Now), out var date))
        {
            errors.Add(new("PaidThrough", "Paid through must be a date (YYYY-MM-DD) from today to 10 years ahead."));
        }

        if (!Plans.TryParseAmount(amount, out var cents))
        {
            errors.Add(new("Amount", "Amount must be from 0 to 999.99 US dollars, with at most two decimals."));
        }

        var methodText = TextRules.Normalize(method);
        var referenceText = TextRules.Normalize(reference);
        TextRules.Check(errors, "Method", "Method", methodText, 0, Plans.MaxPaymentText);
        TextRules.Check(errors, "Reference", "Reference", referenceText, 0, Plans.MaxPaymentText);
        if (errors.Count > 0)
        {
            return Result.Invalid(errors);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (!await db.ProducerOrgs.AnyAsync(o => o.Id == orgId, cancellationToken).ConfigureAwait(false))
        {
            return Result.NotFound;
        }

        // Sending the same form again records nothing more.
        var latest = await LatestAsync(orgId, cancellationToken).ConfigureAwait(false);
        if (latest is not null && latest.PaidThrough == date && latest.AmountCents == cents
            && latest.Method == methodText && latest.Reference == referenceText)
        {
            return Result.Ok(orgId);
        }

        await RecordAsync(adminId, orgId, date, cents, methodText, referenceText, "company.marked-paid", cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok(orgId);
    }

    /// <summary>Ends paid status at once, keeping the history.</summary>
    public async Task<Result> RevokeAsync(Guid adminId, Guid orgId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (!await db.ProducerOrgs.AnyAsync(o => o.Id == orgId, cancellationToken).ConfigureAwait(false))
        {
            return Result.NotFound;
        }

        var paidThrough = await PaidThroughAsync(orgId, cancellationToken).ConfigureAwait(false);
        if (Plans.Tier(paidThrough, Now) == PlanTier.Paid)
        {
            await RecordAsync(adminId, orgId, null, null, string.Empty, string.Empty, "company.payment-revoked", cancellationToken)
                .ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return Result.Ok(orgId);
    }

    /// <summary>
    /// Replaces a company's overrides. A kind in the dictionary is overridden with the value given, empty meaning
    /// unlimited; every other kind follows the plan.
    /// </summary>
    public async Task<Result> SetOverridesAsync(
        Guid adminId, Guid orgId, IReadOnlyDictionary<LimitKind, string?> overrides, CancellationToken cancellationToken)
    {
        var errors = new List<ValidationError>();
        var parsed = new List<OrgLimitOverride>();
        foreach (var (kind, text) in overrides.OrderBy(o => o.Key))
        {
            if (!Plans.TryParseLimit(text, out var value))
            {
                errors.Add(new($"Value_{kind}", LimitError(Plans.Name(kind))));
                continue;
            }

            parsed.Add(new OrgLimitOverride { OrgId = orgId, Kind = kind, Value = value });
        }

        if (errors.Count > 0)
        {
            return Result.Invalid(errors);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (!await db.ProducerOrgs.AnyAsync(o => o.Id == orgId, cancellationToken).ConfigureAwait(false))
        {
            return Result.NotFound;
        }

        db.OrgLimitOverrides.RemoveRange(await db.OrgLimitOverrides.Where(l => l.OrgId == orgId)
            .ToListAsync(cancellationToken).ConfigureAwait(false));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        db.OrgLimitOverrides.AddRange(parsed);
        audit.Add(adminId, "company.limits-overridden", nameof(ProducerOrg), orgId);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok(orgId);
    }

    /// <summary>Why the company cannot have one more active production, by creating or restoring one.</summary>
    internal async Task<string?> RefuseActiveProductionAsync(Guid orgId, CancellationToken cancellationToken)
    {
        var limit = await LimitAsync(orgId, LimitKind.ActiveProductions, cancellationToken).ConfigureAwait(false);
        if (limit is null)
        {
            return null;
        }

        var used = await ActiveProductionsAsync(orgId, cancellationToken).ConfigureAwait(false);
        return used >= limit ? Reached("Active production limit", used, limit.Value) : null;
    }

    /// <summary>Why a production cannot have one more performer.</summary>
    internal async Task<string?> RefusePerformerAsync(Guid productionId, CancellationToken cancellationToken)
    {
        var orgId = await PrimaryAsync(productionId, cancellationToken).ConfigureAwait(false);
        var limit = await LimitAsync(orgId, LimitKind.PerformersPerProduction, cancellationToken).ConfigureAwait(false);
        if (limit is null)
        {
            return null;
        }

        var used = await db.Participations
            .CountAsync(p => p.ProductionId == productionId && p.State != ParticipationState.Revoked, cancellationToken)
            .ConfigureAwait(false);
        return used >= limit ? Reached("Performer limit for this production", used, limit.Value) : null;
    }

    /// <summary>Why the company cannot add records: its storage is full (REQ-PLAN-9).</summary>
    internal async Task<string?> RefuseStorageAsync(Guid orgId, CancellationToken cancellationToken)
    {
        var limit = await LimitAsync(orgId, LimitKind.StorageMiB, cancellationToken).ConfigureAwait(false);
        if (limit is null)
        {
            return null;
        }

        var used = await StoredBytesAsync(orgId, cancellationToken).ConfigureAwait(false);
        return used >= limit.Value * Plans.BytesPerMiB
            ? string.Create(CultureInfo.InvariantCulture, $"Storage limit reached ({Mebibytes(used)} of {limit} MiB).")
            : null;
    }

    internal async Task<string?> RefuseProductionStorageAsync(Guid productionId, CancellationToken cancellationToken) =>
        await RefuseStorageAsync(await PrimaryAsync(productionId, cancellationToken).ConfigureAwait(false), cancellationToken)
            .ConfigureAwait(false);

    /// <summary>Why one more address cannot be invited. Inviting a waiting address again takes no new place.</summary>
    internal async Task<string?> RefuseMemberInvitationAsync(
        Guid orgId, string normalizedEmail, CancellationToken cancellationToken)
    {
        var limit = await LimitAsync(orgId, LimitKind.MembersPerCompany, cancellationToken).ConfigureAwait(false);
        if (limit is null)
        {
            return null;
        }

        var now = Now;
        var used = await db.OrgMembers.CountAsync(m => m.OrgId == orgId, cancellationToken).ConfigureAwait(false)
            + await Pending(orgId, now).Where(i => i.NormalizedEmail != normalizedEmail)
                .Select(i => i.NormalizedEmail).Distinct().CountAsync(cancellationToken).ConfigureAwait(false);
        return used >= limit ? Reached("Member limit", used, limit.Value) : null;
    }

    /// <summary>Why an invited person cannot join: the company already has as many members as allowed.</summary>
    internal async Task<string?> RefuseJoinAsync(Guid orgId, CancellationToken cancellationToken)
    {
        var limit = await LimitAsync(orgId, LimitKind.MembersPerCompany, cancellationToken).ConfigureAwait(false);
        if (limit is null)
        {
            return null;
        }

        var used = await db.OrgMembers.CountAsync(m => m.OrgId == orgId, cancellationToken).ConfigureAwait(false);
        return used >= limit ? Reached("Member limit", used, limit.Value) : null;
    }

    /// <summary>Why the company cannot send one more message this month.</summary>
    internal async Task<string?> RefuseEmailAsync(Guid orgId, CancellationToken cancellationToken)
    {
        var limit = await LimitAsync(orgId, LimitKind.EmailsPerMonth, cancellationToken).ConfigureAwait(false);
        if (limit is null)
        {
            return null;
        }

        var used = await EmailsThisMonthAsync(orgId, cancellationToken).ConfigureAwait(false);
        return used >= limit ? Reached("Monthly email limit", used, limit.Value) : null;
    }

    /// <summary>A message counts once however often it is retried; one that was never sent on purpose does not.</summary>
    private Task<int> EmailsThisMonthAsync(Guid orgId, CancellationToken cancellationToken)
    {
        var start = MessagePolicy.MonthStartUtc(Now);
        var kinds = MessagePolicy.ProducerInitiated.ToArray();
        return db.Outbox.CountAsync(m => m.OrgId == orgId && m.CreatedUtc >= start && kinds.Contains(m.Kind)
            && (m.SentUtc != null || m.WithheldUtc == null), cancellationToken);
    }

    private static string Reached(string what, long used, long limit) =>
        string.Create(CultureInfo.InvariantCulture, $"{what} reached ({used} of {limit}).");

    /// <summary>Bytes as MiB with up to one decimal, for messages and pages.</summary>
    public static string Mebibytes(long bytes) =>
        (bytes / (double)Plans.BytesPerMiB).ToString("0.#", CultureInfo.InvariantCulture);

    private static string LimitError(string name) =>
        $"{name} must be a whole number from 0 to 1,000,000,000, or empty for unlimited.";

    private async Task<long?> LimitAsync(Guid orgId, LimitKind kind, CancellationToken cancellationToken)
    {
        if (await db.OrgLimitOverrides.AsNoTracking()
                .SingleOrDefaultAsync(l => l.OrgId == orgId && l.Kind == kind, cancellationToken)
                .ConfigureAwait(false) is { } own)
        {
            return own.Value;
        }

        var tier = Plans.Tier(await PaidThroughAsync(orgId, cancellationToken).ConfigureAwait(false), Now);
        return await db.PlanLimits.AsNoTracking()
            .SingleOrDefaultAsync(l => l.Tier == tier && l.Kind == kind, cancellationToken)
            .ConfigureAwait(false) is { } saved
            ? saved.Value
            : Plans.Default(tier, kind);
    }

    private Task<Entitlement?> LatestAsync(Guid orgId, CancellationToken cancellationToken) =>
        db.Entitlements.AsNoTracking().Where(e => e.OrgId == orgId).OrderByDescending(e => e.Id)
            .FirstOrDefaultAsync(cancellationToken);

    private async Task<DateOnly?> PaidThroughAsync(Guid orgId, CancellationToken cancellationToken) =>
        (await LatestAsync(orgId, cancellationToken).ConfigureAwait(false))?.PaidThrough;

    private async Task RecordAsync(
        Guid adminId, Guid orgId, DateOnly? paidThrough, int? cents, string method, string reference, string action,
        CancellationToken cancellationToken)
    {
        db.Entitlements.Add(new Entitlement
        {
            OrgId = orgId,
            PaidThrough = paidThrough,
            AmountCents = cents,
            Method = method,
            Reference = reference,
            AdminUserId = adminId,
            CreatedUtc = Now,
        });
        audit.Add(adminId, action, nameof(ProducerOrg), orgId);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private Task<Guid> PrimaryAsync(Guid productionId, CancellationToken cancellationToken) =>
        db.ProductionProducers.Where(p => p.ProductionId == productionId && p.Role == ProducerRole.Primary)
            .Select(p => p.OrgId).SingleAsync(cancellationToken);

    private IQueryable<Guid> Productions(Guid orgId) =>
        db.ProductionProducers.Where(p => p.OrgId == orgId && p.Role == ProducerRole.Primary).Select(p => p.ProductionId);

    private Task<int> ActiveProductionsAsync(Guid orgId, CancellationToken cancellationToken)
    {
        var ids = Productions(orgId);
        return db.Productions.CountAsync(p => ids.Contains(p.Id) && p.ArchivedUtc == null, cancellationToken);
    }

    private IQueryable<OrgInvitation> Pending(Guid orgId, DateTime now) =>
        db.OrgInvitations.Where(i => i.OrgId == orgId && i.UsedUtc == null && i.ExpiresUtc > now
            // An address that has since joined is already counted as a member.
            && !db.OrgMembers.Any(m => m.OrgId == orgId
                && db.Users.Any(u => u.Id == m.UserId && u.NormalizedEmail == i.NormalizedEmail)));

    /// <summary>The record files of the productions the company is the primary producer of (REQ-PLAN-8).</summary>
    private async Task<long> StoredBytesAsync(Guid orgId, CancellationToken cancellationToken)
    {
        var ids = Productions(orgId);
        var submissions = db.Submissions
            .Where(s => db.Participations.Any(p => p.Id == s.ParticipationId && ids.Contains(p.ProductionId)))
            .Select(s => s.Id);
        var documents = await db.Documents.Where(d => submissions.Contains(d.SubmissionId))
            .SumAsync(d => d.Size, cancellationToken).ConfigureAwait(false);
        var pdfs = await db.GeneratedPdfs.Where(p => submissions.Contains(p.SubmissionId))
            .Select(p => p.FileId).ToListAsync(cancellationToken).ConfigureAwait(false);
        return documents + pdfs.Sum(files.Length);
    }
}
