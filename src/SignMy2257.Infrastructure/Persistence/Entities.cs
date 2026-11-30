using Microsoft.AspNetCore.Identity;
using SignMy2257.Core;

namespace SignMy2257.Infrastructure.Persistence;

public sealed class AppUser : IdentityUser<Guid>
{
    /// <summary>When the latest failed sign-in happened; older failures stop counting (REQ-AUTH-4).</summary>
    public DateTime? LastAccessFailureUtc { get; set; }

    /// <summary>Performer invitations and reminders accepted in 24 hours; none chosen means the default.</summary>
    public int? PerformerEmailsPerDay { get; set; }

    /// <summary>Minutes after local midnight of the combined daily email; none means separate emails.</summary>
    public int? DigestMinutes { get; set; }

    public string? DigestTimeZone { get; set; }
}

/// <summary>An email refused by the recipient's daily limit, kept for administrators for 30 days.</summary>
public sealed class EmailRefusal
{
    public Guid Id { get; set; }
    public DateTime Utc { get; set; }
    public Guid OrgId { get; set; }
    public Guid MemberUserId { get; set; }

    /// <summary>The account of the recipient, when the address belongs to one. The address is not kept.</summary>
    public Guid? RecipientUserId { get; set; }
}

public sealed class ProducerOrg
{
    public Guid Id { get; set; }
    public required string LegalName { get; set; }
    public required string ContactLegalName { get; set; }
    public required string CustodianName { get; set; }
    public required string CustodianTitle { get; set; }
    public required string AddressProtected { get; set; }
    public required string CustodianAddressProtected { get; set; }
    public DateTime CreatedUtc { get; set; }

    /// <summary>Set while an administrator has suspended the company.</summary>
    public DateTime? SuspendedUtc { get; set; }
    public string? SuspensionReasonProtected { get; set; }
}

/// <summary>An administrator's value for a tier's limit; without a row the built-in default applies.</summary>
public sealed class PlanLimit
{
    public PlanTier Tier { get; set; }
    public LimitKind Kind { get; set; }
    public long? Value { get; set; }
}

/// <summary>One company's own value for a limit, whatever its tier.</summary>
public sealed class OrgLimitOverride
{
    public Guid OrgId { get; set; }
    public LimitKind Kind { get; set; }
    public long? Value { get; set; }
}

/// <summary>A recorded payment, or a revocation when there is no date. The newest entry applies.</summary>
public sealed class Entitlement
{
    public long Id { get; set; }
    public Guid OrgId { get; set; }
    public DateOnly? PaidThrough { get; set; }
    public int? AmountCents { get; set; }
    public required string Method { get; set; }
    public required string Reference { get; set; }
    public Guid AdminUserId { get; set; }
    public DateTime CreatedUtc { get; set; }
}

public sealed class OrgMember
{
    public Guid OrgId { get; set; }
    public Guid UserId { get; set; }
    public OrgRole Role { get; set; }
}

public sealed class OrgInvitation
{
    public Guid Id { get; set; }
    public Guid OrgId { get; set; }
    public required string NormalizedEmail { get; set; }
    public OrgRole Role { get; set; }
    public required string TokenHash { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime ExpiresUtc { get; set; }
    public DateTime? UsedUtc { get; set; }
}

public enum ProducerRole
{
    Primary = 0,
    CoProducer = 1,
}

public sealed class Production
{
    public Guid Id { get; set; }
    public required string Title { get; set; }
    public required string Identifier { get; set; }
    public DateOnly OriginalDate { get; set; }
    public required string LocationProtected { get; set; }
    public DateTime CreatedUtc { get; set; }

    /// <summary>The retention period counts from here (REQ-DATA-2).</summary>
    public DateTime LastUpdateUtc { get; set; }

    public DateTime? ArchivedUtc { get; set; }
}

public sealed class ProductionUrl
{
    public Guid ProductionId { get; set; }
    public int Position { get; set; }
    public required string Url { get; set; }
}

public sealed class ProductionProducer
{
    public Guid ProductionId { get; set; }
    public Guid OrgId { get; set; }
    public ProducerRole Role { get; set; }
}

/// <summary>An invitation for a company to become a co-producer, sent to one address (REQ-PROD-3).</summary>
public sealed class CoProducerInvitation
{
    public Guid Id { get; set; }
    public Guid ProductionId { get; set; }
    public required string NormalizedEmail { get; set; }
    public required string TokenHash { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime ExpiresUtc { get; set; }
    public DateTime? UsedUtc { get; set; }
    public DateTime? RevokedUtc { get; set; }

    /// <summary>The queued email carrying the link, when one was sent.</summary>
    public Guid? MessageId { get; set; }
}

public sealed class Participation
{
    public Guid Id { get; set; }
    public Guid ProductionId { get; set; }

    /// <summary>The producer's encrypted reference for the performer.</summary>
    public required string LabelProtected { get; set; }

    /// <summary>The performer's encrypted address; erased once they submit or are revoked (REQ-MSG-8).</summary>
    public string? EmailProtected { get; set; }

    /// <summary>The email carrying the current link, when it was emailed.</summary>
    public Guid? MessageId { get; set; }

    public ParticipationState State { get; set; }
    public DateTime CreatedUtc { get; set; }
}

public sealed class Invitation
{
    public Guid Id { get; set; }
    public Guid ParticipationId { get; set; }
    public required string TokenHash { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime ExpiresUtc { get; set; }
    public DateTime? UsedUtc { get; set; }
    public DateTime? RevokedUtc { get; set; }

    /// <summary>The member who issued the link, told when the form is submitted.</summary>
    public Guid? IssuedByUserId { get; set; }
}

/// <summary>A processed upload awaiting submission; the file is encrypted.</summary>
public sealed class StagedImage
{
    public Guid Id { get; set; }
    public Guid ParticipationId { get; set; }
    public ImageKind Kind { get; set; }
    /// <summary>The processed upload, kept so that adjustments can be redone.</summary>
    public Guid SourceFileId { get; set; }

    /// <summary>The image as adjusted: the one that is submitted.</summary>
    public Guid FileId { get; set; }

    public long Size { get; set; }
    public required string Sha256 { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }

    /// <summary>The adjustments as JSON, or empty for none.</summary>
    public string Edit { get; set; } = "";

    /// <summary>Hash of the key held by the browser that uploaded the image.</summary>
    public required string BrowserHash { get; set; }

    public DateTime UploadedUtc { get; set; }
}

public sealed class Submission
{
    public Guid Id { get; set; }
    public Guid ParticipationId { get; set; }
    public int Version { get; set; }

    /// <summary>The encrypted snapshot of everything shown at signing.</summary>
    public required string SnapshotProtected { get; set; }

    public DateTime SignedUtc { get; set; }

    /// <summary>When a member of the primary producer marked it reviewed. This is not an approval.</summary>
    public DateTime? ReviewedUtc { get; set; }

    public Guid? ReviewedByUserId { get; set; }

    /// <summary>When resubmission was requested. The record and its files are kept.</summary>
    public DateTime? RejectedUtc { get; set; }

    public Guid? RejectedByUserId { get; set; }
    public string? RejectionReasonProtected { get; set; }

    /// <summary>The performer's account, when they signed in to submit. Deleting the account clears it.</summary>
    public Guid? PerformerUserId { get; set; }
}

/// <summary>A separate image or signature file, removed after a configured period.</summary>
public sealed class Document
{
    public Guid Id { get; set; }
    public Guid SubmissionId { get; set; }
    public DocumentKind Kind { get; set; }
    public Guid FileId { get; set; }
    public long Size { get; set; }
    public required string Sha256 { get; set; }
}

public sealed class GeneratedPdf
{
    public Guid Id { get; set; }
    public Guid SubmissionId { get; set; }
    public Guid FileId { get; set; }
    public required string Sha256 { get; set; }
    public DateTime CreatedUtc { get; set; }
}

/// <summary>An ID or face image a performer keeps for later forms; the file is encrypted.</summary>
public sealed class SavedImage
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public ImageKind Kind { get; set; }
    public Guid FileId { get; set; }
    public long Size { get; set; }
    public required string Sha256 { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public DateTime UploadedUtc { get; set; }
}

/// <summary>The details a performer chose to keep for later forms.</summary>
public sealed class PerformerProfile
{
    public Guid UserId { get; set; }
    public required string DetailsProtected { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

/// <summary>
/// What a performer has entered but not yet signed, so it can be reviewed first. Only the browser that
/// entered it may see it.
/// </summary>
public sealed class StagedDetails
{
    public Guid ParticipationId { get; set; }
    public required string BrowserHash { get; set; }
    public required string DataProtected { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

/// <summary>One email address, phone number, stage name, or social link of an account; encrypted.</summary>
public sealed class ProfileEntry
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public ContactKind Kind { get; set; }
    public required string ValueProtected { get; set; }
    public DateTime CreatedUtc { get; set; }
}

public sealed class AuditEvent
{
    public long Id { get; set; }
    public Guid? ActorUserId { get; set; }
    public required string Action { get; set; }
    public required string TargetType { get; set; }
    public Guid TargetId { get; set; }
    public DateTime Utc { get; set; }
}

public enum DeletionWarningKind
{
    First = 0,
    Final = 1,
}

/// <summary>A deletion warning to one owner, for one deletion date.</summary>
public sealed class DeletionWarning
{
    public Guid Id { get; set; }
    public Guid ProductionId { get; set; }
    public Guid UserId { get; set; }
    public DeletionWarningKind Kind { get; set; }

    /// <summary>The deletion date warned about. A warning for another date no longer counts.</summary>
    public DateTime DueUtc { get; set; }

    /// <summary>The latest email queued for this warning.</summary>
    public Guid MessageId { get; set; }

    public DateTime QueuedUtc { get; set; }

    /// <summary>When the mail server accepted it.</summary>
    public DateTime? AcceptedUtc { get; set; }

    /// <summary>Set while the latest email has been given up on.</summary>
    public DateTime? FailedUtc { get; set; }

    /// <summary>How many emails for this warning were given up on.</summary>
    public int Failures { get; set; }
}

/// <summary>
/// A company marked for closure. While the row exists the company is read-only; once confirmed, it records only
/// when the kept files are deleted (REQ-DATA-7).
/// </summary>
public sealed class CompanyClosure
{
    public Guid OrgId { get; set; }
    public Guid RequestedByUserId { get; set; }
    public DateTime RequestedUtc { get; set; }

    /// <summary>When the ZIP and SQL were written.</summary>
    public DateTime? ReadyUtc { get; set; }

    /// <summary>When an owner last received the whole ZIP.</summary>
    public DateTime? DownloadedUtc { get; set; }

    /// <summary>When the records were removed.</summary>
    public DateTime? ConfirmedUtc { get; set; }

    /// <summary>When the ZIP and SQL are deleted.</summary>
    public DateTime ExpiresUtc { get; set; }

    /// <summary>A digest of the records the files were made from.</summary>
    public string Fingerprint { get; set; } = "";
}

public sealed class OutboxMessage
{
    public Guid Id { get; set; }
    public required string Kind { get; set; }

    /// <summary>The company a message concerns; none for account messages. It outlives the company.</summary>
    public Guid? OrgId { get; set; }

    /// <summary>A keyed hash of the recipient of an invitation or reminder, cleared after 24 hours.</summary>
    public string? RecipientHash { get; set; }

    /// <summary>The account whose combined daily email the message is waiting for.</summary>
    public Guid? DigestUserId { get; set; }

    /// <summary>The encrypted recipient, subject, and body; cleared once delivery ends.</summary>
    public string? PayloadProtected { get; set; }

    public DateTime CreatedUtc { get; set; }
    public DateTime NextAttemptUtc { get; set; }
    public int Attempts { get; set; }
    public DateTime? SentUtc { get; set; }
    public DateTime? FailedUtc { get; set; }

    /// <summary>When it was decided not to send the message: the address opted out, or it no longer applied.</summary>
    public DateTime? WithheldUtc { get; set; }
}

/// <summary>An address that refused optional messages, kept only as a keyed hash (REQ-MSG-7).</summary>
public sealed class Suppression
{
    public Guid Id { get; set; }
    public required string AddressHash { get; set; }
    public DateTime CreatedUtc { get; set; }
}
