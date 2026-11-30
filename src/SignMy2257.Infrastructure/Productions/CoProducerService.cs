using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Email;
using SignMy2257.Infrastructure.Persistence;

namespace SignMy2257.Infrastructure.Productions;

/// <param name="CanLeave">The user owns this co-producer company and does not own the primary one.</param>
public sealed record CoProducerItem(Guid OrgId, string Name, bool CanLeave);

public sealed record PendingCoProducer(Guid Id, string Email, DateTime ExpiresUtc);

/// <summary>A production's producers as one of their members sees them.</summary>
/// <param name="CanManage">The user owns the primary producer.</param>
/// <param name="Pending">Unused invitations, shown only to those who can manage them.</param>
public sealed record ProducerList(
    string ProductionTitle,
    string Primary,
    bool CanManage,
    bool Archived,
    bool Closing,
    bool Suspended,
    IReadOnlyList<CoProducerItem> CoProducers,
    IReadOnlyList<PendingCoProducer> Pending);

/// <summary>The outcome of an invitation; the link can be read only here.</summary>
public sealed record CoProducerInviteResult(
    Result Result, string? Link = null, bool Emailed = false, string? EmailRefusal = null);

public sealed record CompanyChoice(Guid Id, string Name);

/// <summary>An invitation as its recipient sees it, with the companies they can accept it for.</summary>
public sealed record CoProducerOffer(string ProductionTitle, string Primary, IReadOnlyList<CompanyChoice> Companies);

/// <summary>
/// Co-producer companies (REQ-PROD-3, 4). Owners of the primary producer invite and remove them, an owner of the
/// invited company accepts, and may later leave.
/// </summary>
public sealed class CoProducerService(
    AppDbContext db, ProductionService productions, Outbox outbox, SuppressionService suppressions, AuditLog audit,
    TimeProvider time, IOptions<SignMyOptions> options)
{
    public const int MaxPendingPerProduction = 10;
    public const string EmailField = "Email";
    public const string CompanyField = "Company";

    public async Task<ProducerList?> ListAsync(Guid userId, Guid productionId, CancellationToken cancellationToken)
    {
        if (await productions.GetAsync(userId, productionId, cancellationToken).ConfigureAwait(false) is not { } view)
        {
            return null;
        }

        var producers = await db.ProductionProducers.Where(p => p.ProductionId == productionId)
            .Join(db.ProducerOrgs, p => p.OrgId, o => o.Id, (p, o) => new { p.Role, o.Id, o.LegalName })
            .OrderBy(x => x.Role).ThenBy(x => x.LegalName).ThenBy(x => x.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var owned = await db.OrgMembers.Where(m => m.UserId == userId && m.Role == OrgRole.Owner)
            .Select(m => m.OrgId).ToListAsync(cancellationToken).ConfigureAwait(false);
        var manage = owned.Contains(view.PrimaryOrgId);
        var now = time.GetUtcNow().UtcDateTime;
        var pending = manage
            ? await Live(now).Where(i => i.ProductionId == productionId).OrderBy(i => i.CreatedUtc)
                .Select(i => new PendingCoProducer(i.Id, i.NormalizedEmail, i.ExpiresUtc))
                .ToListAsync(cancellationToken).ConfigureAwait(false)
            : [];
        return new ProducerList(
            view.Details.Title,
            producers[0].LegalName,
            manage,
            view.Archived,
            view.Closing,
            view.Suspended,
            producers.Where(p => p.Role == ProducerRole.CoProducer)
                .Select(p => new CoProducerItem(
                    p.Id, p.LegalName, !manage && !view.Closing && owned.Contains(p.Id)))
                .ToList(),
            pending.Select(p => p with { Email = p.Email.ToLowerInvariant() }).ToList());
    }

    /// <summary>
    /// Creates an invitation and emails it. The email is free; it is not sent to an address that has opted out.
    /// </summary>
    public async Task<CoProducerInviteResult> InviteAsync(
        Guid userId, Guid productionId, string? email, CancellationToken cancellationToken)
    {
        email = TextRules.Normalize(email);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await productions.GetAsync(userId, productionId, cancellationToken).ConfigureAwait(false) is not { } view
            || !await IsOwnerAsync(userId, view.PrimaryOrgId, cancellationToken).ConfigureAwait(false))
        {
            return new(Result.NotFound);
        }

        var refused = view.Closing ? CompanyService.ClosingMessage
            : view.Suspended ? CompanyService.SuspendedMessage
            : view.Archived ? "Restore the production before inviting a co-producer."
            : !MessagePolicy.IsAddress(email) ? "Enter a valid email address."
            : null;
        if (refused is not null)
        {
            return new(Result.Invalid(EmailField, refused));
        }

        var normalized = email.ToUpperInvariant();
        var now = time.GetUtcNow().UtcDateTime;
        var since = now.AddDays(-1);
        if (await db.CoProducerInvitations
            .CountAsync(i => i.NormalizedEmail == normalized && i.CreatedUtc > since, cancellationToken)
            .ConfigureAwait(false) >= CompanyService.InvitationsPerRecipientPerDay)
        {
            return new(Result.Invalid(EmailField, "This address has received the most invitations allowed in 24 hours."));
        }

        // A new invitation to the same address replaces the earlier one.
        var live = await Live(now).Where(i => i.ProductionId == productionId).ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var earlier in live.Where(i => i.NormalizedEmail == normalized))
        {
            earlier.RevokedUtc = now;
        }

        if (live.Count(i => i.NormalizedEmail != normalized) >= MaxPendingPerProduction)
        {
            return new(Result.Invalid(EmailField,
                $"A production can have {MaxPendingPerProduction} unused co-producer invitations. Withdraw one first."));
        }

        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var invitation = new CoProducerInvitation
        {
            Id = Guid.NewGuid(),
            ProductionId = productionId,
            NormalizedEmail = normalized,
            TokenHash = Hash(token),
            CreatedUtc = now,
            ExpiresUtc = now + CompanyService.InvitationLifetime,
        };
        db.CoProducerInvitations.Add(invitation);
        var link = $"{options.Value.PublicBaseUrl?.TrimEnd('/')}/co-producer/{token}";
        var optedOut = await suppressions.IsBlockedAsync(email, cancellationToken).ConfigureAwait(false);
        if (!optedOut)
        {
            var primary = await NameAsync(view.PrimaryOrgId, cancellationToken).ConfigureAwait(false);
            invitation.MessageId = outbox.Add(MessagePolicy.CoProducerInvitation, new EmailMessage(
                email,
                "Co-producer invitation on SignMy2257",
                $"{primary} invites your company to be a co-producer of {view.Details.Title}, with read-only access to its records.\n\n"
                + $"Sign in or register with this email address, then open:\n{link}\n\nThe link expires in 14 days."),
                view.PrimaryOrgId);
        }

        audit.Add(userId, "co-producer.invited", nameof(CoProducerInvitation), invitation.Id);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new(Result.Ok(invitation.Id), link, !optedOut, optedOut
            ? "That address has opted out of messages, so nothing was emailed. You can still copy the invitation link."
            : null);
    }

    public async Task<Result> WithdrawAsync(
        Guid userId, Guid productionId, Guid invitationId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await productions.GetAsync(userId, productionId, cancellationToken).ConfigureAwait(false) is not { } view
            || !await IsOwnerAsync(userId, view.PrimaryOrgId, cancellationToken).ConfigureAwait(false))
        {
            return Result.NotFound;
        }

        if (view.Closing)
        {
            return Result.Invalid(EmailField, CompanyService.ClosingMessage);
        }

        var now = time.GetUtcNow().UtcDateTime;
        var invitation = await Live(now)
            .SingleOrDefaultAsync(i => i.Id == invitationId && i.ProductionId == productionId, cancellationToken)
            .ConfigureAwait(false);
        if (invitation is null)
        {
            return Result.NotFound;
        }

        invitation.RevokedUtc = now;
        audit.Add(userId, "co-producer.invitation-withdrawn", nameof(CoProducerInvitation), invitation.Id);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok(invitationId);
    }

    /// <summary>
    /// Ends a company's access: an owner of the primary removes it, or an owner of that company leaves, and the
    /// primary's owners are told. Allowed while archived or suspended, because it only takes access away.
    /// </summary>
    public async Task<Result> RemoveAsync(Guid userId, Guid productionId, Guid orgId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await productions.GetAsync(userId, productionId, cancellationToken).ConfigureAwait(false) is not { } view)
        {
            return Result.NotFound;
        }

        var manages = await IsOwnerAsync(userId, view.PrimaryOrgId, cancellationToken).ConfigureAwait(false);
        var place = await db.ProductionProducers.SingleOrDefaultAsync(
            p => p.ProductionId == productionId && p.OrgId == orgId && p.Role == ProducerRole.CoProducer,
            cancellationToken).ConfigureAwait(false);
        if (place is null || (!manages && !await IsOwnerAsync(userId, orgId, cancellationToken).ConfigureAwait(false)))
        {
            return Result.NotFound;
        }

        if (view.Closing)
        {
            return Result.Invalid(CompanyField, CompanyService.ClosingMessage);
        }

        db.ProductionProducers.Remove(place);
        var production = await db.Productions.SingleAsync(p => p.Id == productionId, cancellationToken)
            .ConfigureAwait(false);
        production.LastUpdateUtc = time.GetUtcNow().UtcDateTime;
        if (!manages)
        {
            var company = await NameAsync(orgId, cancellationToken).ConfigureAwait(false);
            var owners = await db.OrgMembers.Where(m => m.OrgId == view.PrimaryOrgId && m.Role == OrgRole.Owner)
                .Join(db.Users, m => m.UserId, u => u.Id, (m, u) => u.Email)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var owner in owners)
            {
                outbox.Add(MessagePolicy.CoProducerLeft, new EmailMessage(
                    // Every account has an email address.
                    owner!,
                    "A co-producer left a production",
                    $"{company} is no longer a co-producer of {view.Details.Title}."));
            }
        }

        audit.Add(userId, manages ? "co-producer.removed" : "co-producer.left", nameof(Production), productionId);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok(productionId);
    }

    /// <summary>The offer a link makes to this user, or null when it is not theirs or no longer works.</summary>
    public async Task<CoProducerOffer?> OfferAsync(Guid userId, string token, CancellationToken cancellationToken)
    {
        if (await OpenAsync(userId, token, cancellationToken).ConfigureAwait(false) is not var (_, production, primary))
        {
            return null;
        }

        var companies = await db.OrgMembers.Where(m => m.UserId == userId && m.Role == OrgRole.Owner)
            .Join(db.ProducerOrgs.Where(o => o.SuspendedUtc == null
                    && !db.CompanyClosures.Any(c => c.OrgId == o.Id)
                    && !db.ProductionProducers.Any(p => p.ProductionId == production.Id && p.OrgId == o.Id)),
                m => m.OrgId, o => o.Id, (m, o) => new { o.Id, o.LegalName })
            .OrderBy(o => o.LegalName)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new CoProducerOffer(
            production.Title,
            await NameAsync(primary, cancellationToken).ConfigureAwait(false),
            companies.Select(c => new CompanyChoice(c.Id, c.LegalName)).ToList());
    }

    /// <summary>Makes one of the user's companies a co-producer.</summary>
    public async Task<Result> AcceptAsync(Guid userId, string token, Guid? orgId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await OpenAsync(userId, token, cancellationToken).ConfigureAwait(false) is not var (invitation, production, _))
        {
            return Result.NotFound;
        }

        if (orgId is not { } chosen)
        {
            return Result.Invalid(CompanyField, "Choose a company.");
        }

        if (!await IsOwnerAsync(userId, chosen, cancellationToken).ConfigureAwait(false))
        {
            return Result.NotFound;
        }

        if (await db.ProductionProducers.AnyAsync(p => p.ProductionId == production.Id && p.OrgId == chosen, cancellationToken)
                .ConfigureAwait(false)
            || await db.IsClosingAsync(chosen, cancellationToken).ConfigureAwait(false)
            || await db.IsSuspendedAsync(chosen, cancellationToken).ConfigureAwait(false))
        {
            return Result.Invalid(CompanyField, "That company cannot be added. Choose another.");
        }

        var now = time.GetUtcNow().UtcDateTime;
        invitation.UsedUtc = now;
        production.LastUpdateUtc = now;
        db.ProductionProducers.Add(new ProductionProducer
        {
            ProductionId = production.Id,
            OrgId = chosen,
            Role = ProducerRole.CoProducer,
        });
        audit.Add(userId, "co-producer.joined", nameof(Production), production.Id);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok(production.Id);
    }

    /// <summary>
    /// A live invitation to this user's confirmed address, on a production that is not archived and whose
    /// primary producer is neither suspended nor closing.
    /// </summary>
    private async Task<(CoProducerInvitation, Production, Guid)?> OpenAsync(
        Guid userId, string token, CancellationToken cancellationToken)
    {
        var hash = Hash(token ?? string.Empty);
        var invitation = await Live(time.GetUtcNow().UtcDateTime)
            .SingleOrDefaultAsync(i => i.TokenHash == hash, cancellationToken).ConfigureAwait(false);
        var address = await db.Users.Where(u => u.Id == userId && u.EmailConfirmed).Select(u => u.Email)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (invitation is null || address?.ToUpperInvariant() != invitation.NormalizedEmail)
        {
            return null;
        }

        var production = await db.Productions.SingleAsync(p => p.Id == invitation.ProductionId, cancellationToken)
            .ConfigureAwait(false);
        var primary = await db.ProductionProducers
            .Where(p => p.ProductionId == production.Id && p.Role == ProducerRole.Primary)
            .Select(p => p.OrgId).SingleAsync(cancellationToken).ConfigureAwait(false);
        return production.ArchivedUtc is not null
            || await db.IsClosingAsync(primary, cancellationToken).ConfigureAwait(false)
            || await db.IsSuspendedAsync(primary, cancellationToken).ConfigureAwait(false)
                ? null
                : (invitation, production, primary);
    }

    private IQueryable<CoProducerInvitation> Live(DateTime now) =>
        db.CoProducerInvitations.Where(i => i.UsedUtc == null && i.RevokedUtc == null && i.ExpiresUtc > now);

    private Task<bool> IsOwnerAsync(Guid userId, Guid orgId, CancellationToken cancellationToken) =>
        db.OrgMembers.AnyAsync(m => m.OrgId == orgId && m.UserId == userId && m.Role == OrgRole.Owner, cancellationToken);

    private Task<string> NameAsync(Guid orgId, CancellationToken cancellationToken) =>
        db.ProducerOrgs.Where(o => o.Id == orgId).Select(o => o.LegalName).SingleAsync(cancellationToken);

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
