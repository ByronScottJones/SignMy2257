using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Pdf;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Security;

namespace SignMy2257.Infrastructure.Productions;

public sealed record ProductionSummary(
    Guid Id, string Title, DateOnly OriginalDate, bool Archived, DateTime DeletionDueUtc, bool CoProducer);

public sealed record ProductionView(
    Guid Id,
    Guid PrimaryOrgId,
    bool CanEdit,
    bool Archived,
    DateTime DeletionDueUtc,
    ProductionDetails Details)
{
    /// <summary>The primary producer is marked for closure, so nothing can be changed.</summary>
    public bool Closing { get; init; }

    /// <summary>The primary producer is suspended (REQ-ADM-4).</summary>
    public bool Suspended { get; init; }

    /// <summary>The user's company on this production.</summary>
    public Guid ViewerOrgId { get; init; }

    /// <summary>The user owns the primary producer, so may delete the production and its records.</summary>
    public bool CanDelete { get; init; }
}

/// <summary>Every method takes the signed-in user and authorizes through company membership (REQ-SEC-1).</summary>
public sealed class ProductionService(
    AppDbContext db, EnvelopeCipher cipher, AuditLog audit, TimeProvider time, IOptions<SignMyOptions> options, PlanService plans)
{
    /// <summary>The company's productions, or null when the user is not a member.</summary>
    public async Task<IReadOnlyList<ProductionSummary>?> ListAsync(Guid userId, Guid orgId, CancellationToken cancellationToken)
    {
        if (!await IsMemberAsync(userId, orgId, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var rows = await db.ProductionProducers.Where(p => p.OrgId == orgId)
            .Join(db.Productions, p => p.ProductionId, x => x.Id, (p, x) => new { p.Role, Production = x })
            .AsNoTracking()
            .OrderByDescending(x => x.Production.OriginalDate).ThenBy(x => x.Production.Title)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(x => new ProductionSummary(
            x.Production.Id, x.Production.Title, x.Production.OriginalDate, x.Production.ArchivedUtc is not null,
            Due(x.Production), x.Role == ProducerRole.CoProducer)).ToList();
    }

    /// <summary>Visible to members of any producer company; editable by members of the primary one.</summary>
    public async Task<ProductionView?> GetAsync(Guid userId, Guid productionId, CancellationToken cancellationToken)
    {
        var roles = await RolesAsync(userId, productionId, cancellationToken).ConfigureAwait(false);
        if (roles.Count == 0)
        {
            return null;
        }

        var production = await db.Productions.AsNoTracking()
            .SingleAsync(p => p.Id == productionId, cancellationToken).ConfigureAwait(false);
        var primary = await db.ProductionProducers
            .Where(p => p.ProductionId == productionId && p.Role == ProducerRole.Primary)
            .Select(p => p.OrgId)
            .SingleAsync(cancellationToken).ConfigureAwait(false);
        var closing = await db.IsClosingAsync(primary, cancellationToken).ConfigureAwait(false);
        // The company the user sees it through, which is the primary one when they belong to it.
        var viewer = await db.ProductionProducers.Where(p => p.ProductionId == productionId)
            .Join(db.OrgMembers.Where(m => m.UserId == userId), p => p.OrgId, m => m.OrgId, (p, m) => p)
            .OrderBy(p => p.Role).Select(p => p.OrgId)
            .FirstAsync(cancellationToken).ConfigureAwait(false);
        return new ProductionView(
            production.Id,
            primary,
            roles.Contains(ProducerRole.Primary) && !closing,
            production.ArchivedUtc is not null,
            Due(production),
            await DetailsAsync(production, cancellationToken).ConfigureAwait(false))
        {
            Closing = closing,
            ViewerOrgId = viewer,
            Suspended = await db.IsSuspendedAsync(primary, cancellationToken).ConfigureAwait(false),
            CanDelete = !closing && await db.OrgMembers
                .AnyAsync(m => m.OrgId == primary && m.UserId == userId && m.Role == OrgRole.Owner, cancellationToken)
                .ConfigureAwait(false),
        };
    }

    /// <summary>Reads and decrypts a production. Callers must already have authorized the reader.</summary>
    internal async Task<ProductionDetails> DetailsAsync(Production production, CancellationToken cancellationToken) => new()
    {
        Title = production.Title,
        Identifier = production.Identifier,
        OriginalDate = production.OriginalDate,
        Location = cipher.Unprotect(production.LocationProtected, LocationContext(production.Id)),
        Urls = await db.ProductionUrls.Where(u => u.ProductionId == production.Id)
            .OrderBy(u => u.Position).Select(u => u.Url)
            .ToListAsync(cancellationToken).ConfigureAwait(false),
    };

    public async Task<Result> CreateAsync(Guid userId, Guid orgId, ProductionDetails details, CancellationToken cancellationToken)
    {
        if (!await IsMemberAsync(userId, orgId, cancellationToken).ConfigureAwait(false))
        {
            return Result.NotFound;
        }

        var normalized = details.Normalized();
        var errors = Validate(normalized);
        if (errors.Count > 0)
        {
            return Result.Invalid(errors);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await db.IsClosingAsync(orgId, cancellationToken).ConfigureAwait(false))
        {
            return Result.Invalid("Title", CompanyService.ClosingMessage);
        }

        if (await db.IsSuspendedAsync(orgId, cancellationToken).ConfigureAwait(false))
        {
            return Result.Invalid("Title", CompanyService.SuspendedMessage);
        }

        if ((await plans.RefuseActiveProductionAsync(orgId, cancellationToken).ConfigureAwait(false)
                ?? await plans.RefuseStorageAsync(orgId, cancellationToken).ConfigureAwait(false)) is { } full)
        {
            return Result.Invalid("Title", full);
        }

        var now = time.GetUtcNow().UtcDateTime;
        var id = Guid.NewGuid();
        var production = new Production { Id = id, Title = string.Empty, Identifier = string.Empty, LocationProtected = string.Empty, CreatedUtc = now };
        Apply(production, normalized, now);
        db.Productions.Add(production);
        db.ProductionProducers.Add(new ProductionProducer { ProductionId = id, OrgId = orgId, Role = ProducerRole.Primary });
        AddUrls(id, normalized.Urls);
        audit.Add(userId, "production.created", nameof(Production), id);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok(id);
    }

    public async Task<Result> UpdateAsync(Guid userId, Guid productionId, ProductionDetails details, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var roles = await RolesAsync(userId, productionId, cancellationToken).ConfigureAwait(false);
        if (!roles.Contains(ProducerRole.Primary))
        {
            return Result.NotFound;
        }

        if (await db.IsProductionClosingAsync(productionId, cancellationToken).ConfigureAwait(false))
        {
            return Result.Invalid("Title", CompanyService.ClosingMessage);
        }

        var production = await db.Productions.SingleAsync(p => p.Id == productionId, cancellationToken).ConfigureAwait(false);
        if (production.ArchivedUtc is not null)
        {
            return Result.Invalid("Title", "Restore the production before changing it.");
        }

        var normalized = details.Normalized();
        var errors = Validate(normalized);
        if (errors.Count > 0)
        {
            return Result.Invalid(errors);
        }

        Apply(production, normalized, time.GetUtcNow().UtcDateTime);
        await db.ProductionUrls.Where(u => u.ProductionId == productionId)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        AddUrls(productionId, normalized.Urls);
        audit.Add(userId, "production.updated", nameof(Production), productionId);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok(productionId);
    }

    /// <summary>Archives or restores. Neither restarts the retention period (REQ-DATA-2).</summary>
    private List<ValidationError> Validate(ProductionDetails details)
    {
        var errors = details.Validate(Today()).ToList();
        PrintableDetails.Check(errors, details);
        return errors;
    }

    public async Task<Result> SetArchivedAsync(Guid userId, Guid productionId, bool archived, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var roles = await RolesAsync(userId, productionId, cancellationToken).ConfigureAwait(false);
        if (!roles.Contains(ProducerRole.Primary))
        {
            return Result.NotFound;
        }

        if (await db.IsProductionClosingAsync(productionId, cancellationToken).ConfigureAwait(false))
        {
            return Result.Invalid("Title", CompanyService.ClosingMessage);
        }

        var production = await db.Productions.SingleAsync(p => p.Id == productionId, cancellationToken).ConfigureAwait(false);
        if ((production.ArchivedUtc is not null) != archived)
        {
            production.ArchivedUtc = archived ? time.GetUtcNow().UtcDateTime : null;
            audit.Add(userId, archived ? "production.archived" : "production.restored", nameof(Production), productionId);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return Result.Ok(productionId);
    }

    private void Apply(Production production, ProductionDetails details, DateTime now)
    {
        production.Title = details.Title;
        production.Identifier = details.Identifier;
        // Validation has already required the date.
        production.OriginalDate = details.OriginalDate!.Value;
        production.LocationProtected = cipher.Protect(details.Location, LocationContext(production.Id));
        production.LastUpdateUtc = now;
    }

    private void AddUrls(Guid productionId, IReadOnlyList<string> urls) =>
        db.ProductionUrls.AddRange(urls.Select((url, position) =>
            new ProductionUrl { ProductionId = productionId, Position = position, Url = url }));

    private Task<bool> IsMemberAsync(Guid userId, Guid orgId, CancellationToken cancellationToken) =>
        db.OrgMembers.AnyAsync(m => m.OrgId == orgId && m.UserId == userId, cancellationToken);

    /// <summary>The producer roles the user holds on a production through any of their companies.</summary>
    private async Task<List<ProducerRole>> RolesAsync(Guid userId, Guid productionId, CancellationToken cancellationToken) =>
        await db.ProductionProducers.Where(p => p.ProductionId == productionId)
            .Join(db.OrgMembers.Where(m => m.UserId == userId), p => p.OrgId, m => m.OrgId, (p, m) => p.Role)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    private DateTime Due(Production production) =>
        Retention.DeletionDueUtc(production.LastUpdateUtc, options.Value.RetentionDays);

    private DateOnly Today() => DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);

    private static string LocationContext(Guid id) => $"production:{id:D}:location";
}
