using System.Buffers.Text;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Email;
using SignMy2257.Infrastructure.Pdf;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Security;

namespace SignMy2257.Infrastructure.Companies;

/// <summary>NotFound also covers "not allowed", so callers cannot probe for other companies.</summary>
public enum Outcome
{
    Ok,
    NotFound,
    Invalid,
}

public sealed record Result(Outcome Outcome, IReadOnlyList<ValidationError> Errors, Guid Id = default)
{
    public static Result Ok(Guid id) => new(Outcome.Ok, [], id);
    public static Result NotFound { get; } = new(Outcome.NotFound, []);
    public static Result Invalid(IReadOnlyList<ValidationError> errors) => new(Outcome.Invalid, errors);
    public static Result Invalid(string field, string message) => Invalid([new ValidationError(field, message)]);
}

public sealed record CompanySummary(Guid Id, string LegalName, OrgRole Role);

public sealed record CompanyView(Guid Id, OrgRole Role, CompanyDetails Details)
{
    /// <summary>The company is marked for closure, so nothing can be changed.</summary>
    public bool Closing { get; init; }

    /// <summary>An administrator suspended the company (REQ-ADM-4).</summary>
    public bool Suspended { get; init; }

    /// <summary>Why, for owners only.</summary>
    public string? SuspensionReason { get; init; }
}

public sealed record MemberView(Guid UserId, string Email, OrgRole Role);

/// <summary>Every method takes the signed-in user and authorizes against membership (REQ-SEC-1).</summary>
public sealed class CompanyService(
    AppDbContext db, EnvelopeCipher cipher, AuditLog audit, Outbox outbox, PlanService plans, TimeProvider time,
    IOptions<SignMyOptions> options)
{
    public static readonly TimeSpan InvitationLifetime = TimeSpan.FromDays(14);
    public const int InvitationsPerRecipientPerDay = 3;
    internal const string ClosingMessage = "The company is being closed, so nothing can be changed.";

    internal const string SuspendedMessage =
        "The company is suspended, so it cannot create productions, invite anyone, or send messages.";

    public async Task<IReadOnlyList<CompanySummary>> ListAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.OrgMembers.Where(m => m.UserId == userId)
            .Join(db.ProducerOrgs, m => m.OrgId, o => o.Id, (m, o) => new { o.Id, o.LegalName, m.Role })
            .OrderBy(x => x.LegalName)
            .Select(x => new CompanySummary(x.Id, x.LegalName, x.Role))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<CompanyView?> GetAsync(Guid userId, Guid orgId, CancellationToken cancellationToken)
    {
        var role = await RoleAsync(userId, orgId, cancellationToken).ConfigureAwait(false);
        if (role is null || !CompanyAccess.CanView(role))
        {
            return null;
        }

        var org = await db.ProducerOrgs.AsNoTracking().SingleAsync(o => o.Id == orgId, cancellationToken).ConfigureAwait(false);
        return new CompanyView(org.Id, role.Value, Details(org))
        {
            Closing = await db.IsClosingAsync(orgId, cancellationToken).ConfigureAwait(false),
            Suspended = org.SuspendedUtc is not null,
            SuspensionReason = CompanyAccess.CanManage(role) ? SuspensionReason(org) : null,
        };
    }

    /// <summary>Decrypts why a company is suspended. Callers must already have authorized the reader.</summary>
    internal string? SuspensionReason(ProducerOrg org) => org.SuspensionReasonProtected is { } reason
        ? cipher.Unprotect(reason, SuspensionContext(org.Id))
        : null;

    internal static string SuspensionContext(Guid orgId) => $"org:{orgId:D}:suspension";

    /// <summary>Decrypts a company. Callers must already have authorized the reader.</summary>
    internal CompanyDetails Details(ProducerOrg org) => new()
    {
        LegalName = org.LegalName,
        ContactLegalName = org.ContactLegalName,
        CustodianName = org.CustodianName,
        CustodianTitle = org.CustodianTitle,
        Address = Open(org.AddressProtected, org.Id, "address"),
        CustodianAddress = Open(org.CustodianAddressProtected, org.Id, "custodian-address"),
    };

    public async Task<Result> CreateAsync(Guid userId, CompanyDetails details, CancellationToken cancellationToken)
    {
        // REQ-AUTH-1: the address must be confirmed before using a producer company.
        if (!await db.Users.AnyAsync(u => u.Id == userId && u.EmailConfirmed, cancellationToken).ConfigureAwait(false))
        {
            return Result.NotFound;
        }

        var normalized = details.Normalized();
        var errors = Validate(normalized);
        if (errors.Count > 0)
        {
            return Result.Invalid(errors);
        }

        var id = Guid.NewGuid();
        var org = new ProducerOrg
        {
            Id = id,
            LegalName = normalized.LegalName,
            ContactLegalName = normalized.ContactLegalName,
            CustodianName = normalized.CustodianName,
            CustodianTitle = normalized.CustodianTitle,
            AddressProtected = Seal(normalized.Address, id, "address"),
            CustodianAddressProtected = Seal(normalized.CustodianAddress, id, "custodian-address"),
            CreatedUtc = time.GetUtcNow().UtcDateTime,
        };
        db.ProducerOrgs.Add(org);
        db.OrgMembers.Add(new OrgMember { OrgId = id, UserId = userId, Role = OrgRole.Owner });
        audit.Add(userId, "company.created", nameof(ProducerOrg), id);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok(id);
    }

    public async Task<Result> UpdateAsync(Guid userId, Guid orgId, CompanyDetails details, CancellationToken cancellationToken)
    {
        if (!CompanyAccess.CanManage(await RoleAsync(userId, orgId, cancellationToken).ConfigureAwait(false)))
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
            return Result.Invalid("LegalName", ClosingMessage);
        }

        var org = await db.ProducerOrgs.SingleAsync(o => o.Id == orgId, cancellationToken).ConfigureAwait(false);
        org.LegalName = normalized.LegalName;
        org.ContactLegalName = normalized.ContactLegalName;
        org.CustodianName = normalized.CustodianName;
        org.CustodianTitle = normalized.CustodianTitle;
        org.AddressProtected = Seal(normalized.Address, orgId, "address");
        org.CustodianAddressProtected = Seal(normalized.CustodianAddress, orgId, "custodian-address");
        audit.Add(userId, "company.updated", nameof(ProducerOrg), orgId);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok(orgId);
    }

    private static List<ValidationError> Validate(CompanyDetails details)
    {
        var errors = details.Validate().ToList();
        PrintableDetails.Check(errors, details);
        return errors;
    }

    public async Task<IReadOnlyList<MemberView>?> ListMembersAsync(Guid userId, Guid orgId, CancellationToken cancellationToken)
    {
        if (!CompanyAccess.CanManage(await RoleAsync(userId, orgId, cancellationToken).ConfigureAwait(false)))
        {
            return null;
        }

        return await db.OrgMembers.Where(m => m.OrgId == orgId)
            .Join(db.Users, m => m.UserId, u => u.Id, (m, u) => new { u.Id, u.Email, m.Role })
            .OrderBy(x => x.Email)
            .Select(x => new MemberView(x.Id, x.Email ?? string.Empty, x.Role))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result> InviteAsync(Guid userId, Guid orgId, string email, OrgRole role, CancellationToken cancellationToken)
    {
        if (!CompanyAccess.CanManage(await RoleAsync(userId, orgId, cancellationToken).ConfigureAwait(false)))
        {
            return Result.NotFound;
        }

        email = (email ?? string.Empty).Trim();
        if (email.Length > 254 || !MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)
        {
            return Result.Invalid("Email", "Enter a valid email address.");
        }

        if (!Enum.IsDefined(role))
        {
            return Result.Invalid("Role", "Choose a role.");
        }

        if (await db.IsClosingAsync(orgId, cancellationToken).ConfigureAwait(false))
        {
            return Result.Invalid("Email", ClosingMessage);
        }

        var normalized = email.ToUpperInvariant();
        var now = time.GetUtcNow().UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await db.IsSuspendedAsync(orgId, cancellationToken).ConfigureAwait(false))
        {
            return Result.Invalid("Email", SuspendedMessage);
        }

        var since = now.AddDays(-1);
        var recent = await db.OrgInvitations
            .CountAsync(i => i.NormalizedEmail == normalized && i.CreatedUtc > since, cancellationToken)
            .ConfigureAwait(false);
        if (recent >= InvitationsPerRecipientPerDay)
        {
            return Result.Invalid("Email", "This address has received the most invitations allowed in 24 hours.");
        }

        if (await plans.RefuseMemberInvitationAsync(orgId, normalized, cancellationToken).ConfigureAwait(false) is { } full)
        {
            return Result.Invalid("Email", full);
        }

        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var invitation = new OrgInvitation
        {
            Id = Guid.NewGuid(),
            OrgId = orgId,
            NormalizedEmail = normalized,
            Role = role,
            TokenHash = Hash(token),
            CreatedUtc = now,
            ExpiresUtc = now + InvitationLifetime,
        };
        db.OrgInvitations.Add(invitation);
        var company = await db.ProducerOrgs.Where(o => o.Id == orgId).Select(o => o.LegalName)
            .SingleAsync(cancellationToken).ConfigureAwait(false);
        var link = $"{options.Value.PublicBaseUrl?.TrimEnd('/')}/join/{token}";
        outbox.Add("member-invitation", new EmailMessage(
            email,
            "You are invited to a company on SignMy2257",
            $"You have been invited to join {company}.\n\nSign in or register with this email address, then open:\n{link}\n\nThe link expires in 14 days."), orgId);
        audit.Add(userId, "member.invited", nameof(OrgInvitation), invitation.Id);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok(invitation.Id);
    }

    /// <summary>Joins the company when the token is live and was sent to this user's confirmed address.</summary>
    public async Task<Result> AcceptInvitationAsync(Guid userId, string token, CancellationToken cancellationToken)
    {
        var hash = Hash(token ?? string.Empty);
        var now = time.GetUtcNow().UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var invitation = await db.OrgInvitations
            .SingleOrDefaultAsync(i => i.TokenHash == hash && i.UsedUtc == null && i.ExpiresUtc > now, cancellationToken)
            .ConfigureAwait(false);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId && u.EmailConfirmed, cancellationToken)
            .ConfigureAwait(false);
        if (invitation is null || user?.Email is null || user.Email.ToUpperInvariant() != invitation.NormalizedEmail
            || await db.IsClosingAsync(invitation.OrgId, cancellationToken).ConfigureAwait(false)
            || await db.IsSuspendedAsync(invitation.OrgId, cancellationToken).ConfigureAwait(false))
        {
            return Result.NotFound;
        }

        invitation.UsedUtc = now;
        if (await RoleAsync(userId, invitation.OrgId, cancellationToken).ConfigureAwait(false) is null)
        {
            if (await plans.RefuseJoinAsync(invitation.OrgId, cancellationToken).ConfigureAwait(false) is { } full)
            {
                return Result.Invalid("Role", full);
            }

            db.OrgMembers.Add(new OrgMember { OrgId = invitation.OrgId, UserId = userId, Role = invitation.Role });
        }

        audit.Add(userId, "member.joined", nameof(ProducerOrg), invitation.OrgId);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok(invitation.OrgId);
    }

    /// <summary>Changes a member's role, or removes the member when the role is null.</summary>
    public async Task<Result> SetMemberAsync(Guid userId, Guid orgId, Guid memberId, OrgRole? role, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (!CompanyAccess.CanManage(await RoleAsync(userId, orgId, cancellationToken).ConfigureAwait(false)))
        {
            return Result.NotFound;
        }

        if (await db.IsClosingAsync(orgId, cancellationToken).ConfigureAwait(false))
        {
            return Result.Invalid("Role", ClosingMessage);
        }

        if (role is { } requested && !Enum.IsDefined(requested))
        {
            return Result.Invalid("Role", "Choose a role.");
        }

        var member = await db.OrgMembers
            .SingleOrDefaultAsync(m => m.OrgId == orgId && m.UserId == memberId, cancellationToken)
            .ConfigureAwait(false);
        if (member is null)
        {
            return Result.NotFound;
        }

        if (member.Role == OrgRole.Owner && role != OrgRole.Owner
            && await db.OrgMembers.CountAsync(m => m.OrgId == orgId && m.Role == OrgRole.Owner, cancellationToken)
                .ConfigureAwait(false) == 1)
        {
            return Result.Invalid("Role", "A company must keep at least one owner.");
        }

        if (role is { } newRole)
        {
            member.Role = newRole;
        }
        else
        {
            db.OrgMembers.Remove(member);
        }

        audit.Add(userId, role is null ? "member.removed" : "member.role-changed", nameof(AppUser), memberId);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok(orgId);
    }

    private async Task<OrgRole?> RoleAsync(Guid userId, Guid orgId, CancellationToken cancellationToken) =>
        (await db.OrgMembers.AsNoTracking()
            .SingleOrDefaultAsync(m => m.OrgId == orgId && m.UserId == userId, cancellationToken)
            .ConfigureAwait(false))?.Role;

    private string Seal(Address address, Guid orgId, string field) =>
        cipher.Protect(JsonSerializer.Serialize(address), $"org:{orgId:D}:{field}");

    private Address Open(string value, Guid orgId, string field) =>
        JsonSerializer.Deserialize<Address>(cipher.Unprotect(value, $"org:{orgId:D}:{field}")) ?? new Address();

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
