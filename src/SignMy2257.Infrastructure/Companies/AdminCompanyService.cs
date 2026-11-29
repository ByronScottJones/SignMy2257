using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Email;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Security;

namespace SignMy2257.Infrastructure.Companies;

public sealed record AdminCompany(
    Guid Id, string LegalName, IReadOnlyList<string> Owners, int Members, int Productions, DateTime CreatedUtc,
    DateTime? SuspendedUtc, bool Closing)
{
    /// <summary>Filled only when one company is read.</summary>
    public string? SuspensionReason { get; init; }
}

/// <summary>
/// What an administrator sees and does with companies: no performer data (REQ-ADM-2). Callers must have
/// authorized the administrator.
/// </summary>
public sealed class AdminCompanyService(
    AppDbContext db, EnvelopeCipher cipher, AuditLog audit, Outbox outbox, CompanyService companies,
    TimeProvider time, IOptions<SignMyOptions> options)
{
    public const int MaxSearch = 254;
    public const int MaxReason = 500;

    /// <summary>Companies whose legal name or an owner's address holds the text, ignoring case (REQ-ADM-3).</summary>
    public async Task<(Paged<AdminCompany>? Found, IReadOnlyList<ValidationError> Errors)> SearchAsync(
        string? search, int? page, CancellationToken cancellationToken)
    {
        var text = TextRules.Normalize(search);
        var errors = new List<ValidationError>();
        TextRules.Check(errors, "Search", "Search", text, 0, MaxSearch);
        if (errors.Count > 0)
        {
            return (null, errors);
        }

        // SQLite ignores case for ASCII only, so names are matched here.
        var found = (await ReadAsync(null, cancellationToken).ConfigureAwait(false))
            .Where(c => text.Length == 0 || c.LegalName.Contains(text, StringComparison.OrdinalIgnoreCase)
                || c.Owners.Any(o => o.Contains(text, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(c => c.LegalName, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Id)
            .ToList();
        return (Paging.Of(found, page), errors);
    }

    public async Task<AdminCompany?> GetAsync(Guid orgId, CancellationToken cancellationToken)
    {
        if ((await ReadAsync(orgId, cancellationToken).ConfigureAwait(false)).SingleOrDefault() is not { } company)
        {
            return null;
        }

        var org = await db.ProducerOrgs.AsNoTracking().SingleAsync(o => o.Id == orgId, cancellationToken)
            .ConfigureAwait(false);
        return company with { SuspensionReason = companies.SuspensionReason(org) };
    }

    /// <summary>Suspends a company and tells its owners why (REQ-ADM-4).</summary>
    public async Task<Result> SuspendAsync(
        Guid adminId, Guid orgId, string? reason, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var org = await db.ProducerOrgs.SingleOrDefaultAsync(o => o.Id == orgId, cancellationToken).ConfigureAwait(false);
        if (org is null)
        {
            return Result.NotFound;
        }

        // Sending the form again changes nothing and sends nothing.
        if (org.SuspendedUtc is not null)
        {
            return Result.Ok(orgId);
        }

        var text = TextRules.Normalize(reason);
        var errors = new List<ValidationError>();
        TextRules.Check(errors, "Reason", "Reason", text, 1, MaxReason);
        if (errors.Count > 0)
        {
            return Result.Invalid(errors);
        }

        org.SuspendedUtc = time.GetUtcNow().UtcDateTime;
        org.SuspensionReasonProtected = cipher.Protect(text, CompanyService.SuspensionContext(orgId));
        var link = $"{options.Value.PublicBaseUrl?.TrimEnd('/')}/companies/{orgId:D}";
        foreach (var owner in await OwnersAsync(orgId, cancellationToken).ConfigureAwait(false))
        {
            outbox.Add("company-suspended", new EmailMessage(
                owner.Email,
                "Your company on SignMy2257 was suspended",
                $"{org.LegalName} was suspended.\n\nReason: {text}\n\nIt cannot create productions, invite anyone, "
                + $"or send messages, and unused performer links do not work. Its records remain available:\n{link}"),
                orgId);
        }

        audit.Add(adminId, "company.suspended", nameof(ProducerOrg), orgId);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok(orgId);
    }

    public async Task<Result> ReinstateAsync(Guid adminId, Guid orgId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var org = await db.ProducerOrgs.SingleOrDefaultAsync(o => o.Id == orgId, cancellationToken).ConfigureAwait(false);
        if (org is null)
        {
            return Result.NotFound;
        }

        if (org.SuspendedUtc is not null)
        {
            org.SuspendedUtc = null;
            org.SuspensionReasonProtected = null;
            audit.Add(adminId, "company.reinstated", nameof(ProducerOrg), orgId);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return Result.Ok(orgId);
    }

    private sealed record Owner(Guid OrgId, string Email);

    private async Task<List<Owner>> OwnersAsync(Guid? orgId, CancellationToken cancellationToken) =>
        await db.OrgMembers.Where(m => m.Role == OrgRole.Owner && (orgId == null || m.OrgId == orgId))
            .Join(db.Users, m => m.UserId, u => u.Id, (m, u) => new { m.OrgId, u.Email })
            .OrderBy(x => x.Email)
            .Select(x => new Owner(x.OrgId, x.Email ?? string.Empty))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    private async Task<List<AdminCompany>> ReadAsync(Guid? orgId, CancellationToken cancellationToken)
    {
        var owners = (await OwnersAsync(orgId, cancellationToken).ConfigureAwait(false))
            .ToLookup(o => o.OrgId, o => o.Email);
        var rows = await db.ProducerOrgs.Where(o => orgId == null || o.Id == orgId)
            .Select(o => new
            {
                o.Id,
                o.LegalName,
                o.CreatedUtc,
                o.SuspendedUtc,
                Members = db.OrgMembers.Count(m => m.OrgId == o.Id),
                Productions = db.ProductionProducers.Count(p => p.OrgId == o.Id && p.Role == ProducerRole.Primary),
                Closing = db.CompanyClosures.Any(c => c.OrgId == o.Id),
            })
            .AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(r => new AdminCompany(
            r.Id, r.LegalName, owners[r.Id].ToList(), r.Members, r.Productions, r.CreatedUtc, r.SuspendedUtc, r.Closing))
            .ToList();
    }
}
