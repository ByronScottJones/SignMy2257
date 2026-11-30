using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Images;
using SignMy2257.Infrastructure.Pdf;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Security;
using SignMy2257.Infrastructure.Storage;

namespace SignMy2257.Infrastructure.Productions;

/// <summary>What the performer is shown before signing. The version changes when any of it changes.</summary>
public sealed record SigningPage(
    OpenInvitation Invitation,
    IReadOnlyList<UploadedImage> Images,
    IReadOnlyList<string> DataHandling,
    IReadOnlyList<string> Attestation,
    string Version);

/// <summary>The document as it will be signed, built from the details held for this browser.</summary>
/// <param name="Problems">What must be corrected before it can be signed.</param>
/// <param name="Version">Changes when anything shown changes, other than the performer's addendum.</param>
public sealed record ReviewPage(
    SigningPage Signing,
    SubmissionDraft Draft,
    SubmissionSnapshot Document,
    IReadOnlyList<ValidationError> Problems,
    string Version);

public sealed record SubmissionRequest(
    bool AcceptsDataHandling, bool Attests, byte[]? Signature, string ReviewedVersion)
{
    /// <summary>Text the performer adds to the record, above the signature.</summary>
    public string Addendum { get; init; } = "";

    /// <summary>The signed-in performer, if any: the record is listed in that account.</summary>
    public Guid? AccountId { get; init; }

    /// <summary>The performer asked to keep these details in the account for later forms.</summary>
    public bool SaveDetails { get; init; }
}

public sealed record RecordVersion(int Version, DateTime SignedUtc, bool Rejected);

/// <summary>One version of a performer's record, with where it stands (REQ-PROD-5, REQ-PERF-7).</summary>
public sealed record RecordView(
    Guid SubmissionId, string ProductionTitle, SubmissionSnapshot Snapshot, IReadOnlyList<DocumentKind> Images, bool HasPdf)
{
    public int Version { get; init; }

    /// <summary>Every version, newest first.</summary>
    public IReadOnlyList<RecordVersion> Versions { get; init; } = [];

    public DateTime? ReviewedUtc { get; init; }
    public string? Reviewer { get; init; }
    public DateTime? RejectedUtc { get; init; }
    public string? RejectionReason { get; init; }
    public bool CanMarkReviewed { get; init; }
    public bool CanRequestResubmission { get; init; }

    /// <summary>The primary producer is suspended, so a resubmission request is refused.</summary>
    public bool ProducerSuspended { get; init; }

    /// <summary>What has changed since signing, for the version awaiting nothing but the producer.</summary>
    public IReadOnlyList<string> Differences { get; init; } = [];

    public IReadOnlyList<string> Problems { get; init; } = [];
}

public sealed record RecordFile(byte[] Content, string ContentType, string? FileName);

/// <summary>All that someone scanning a record's code may learn without access to it (REQ-PDF-8).</summary>
public sealed record RecordSummary(Guid ProductionId, string ProductionTitle, DateOnly? OriginalDate, string Producer);

public sealed class SubmissionService(
    AppDbContext db,
    EnvelopeCipher cipher,
    EncryptedFileStore files,
    AuditLog audit,
    InvitationService invitations,
    UploadService uploads,
    DraftService drafts,
    ProductionService productions,
    PerformerMailer mailer,
    TimeProvider time,
    IOptions<SignMyOptions> options)
{
    public const string AgreementField = "Agreement";
    public const string SignatureField = "Signature";
    public const string AddendumField = "Addendum";

    public async Task<SigningPage?> PrepareAsync(string token, string? browserKey, CancellationToken cancellationToken)
    {
        if (await invitations.OpenAsync(token, cancellationToken).ConfigureAwait(false) is not { } invitation
            || await uploads.ListAsync(token, browserKey, cancellationToken).ConfigureAwait(false) is not { } images)
        {
            return null;
        }

        var dataHandling = Statements.DataHandling(options.Value.OriginalImageDays, options.Value.RetentionDays);
        var shown = JsonSerializer.Serialize(new
        {
            invitation.Producers,
            invitation.Production,
            Images = images.Where(i => i.Mine).OrderBy(i => i.Kind).Select(i => i.Sha256),
            dataHandling,
            Statements.Version,
        });
        return new SigningPage(invitation, images, dataHandling, Statements.Attestation,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(shown))));
    }

    /// <summary>Everything wrong with the details and photos, before any signature (REQ-PERF-12).</summary>
    public IReadOnlyList<ValidationError> CheckDetails(SigningPage page, PerformerDetails performer)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(performer);
        var normalized = performer.Normalized();
        var errors = normalized
            // An invitation opens only for a production with a date.
            .Validate(page.Invitation.Production.OriginalDate!.Value, DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime))
            .ToList();
        PrintableDetails.Check(errors, normalized);
        errors.AddRange(RequiredImages.Check(normalized.IdType, page.Images.Where(i => i.Mine).Select(i => i.Kind).ToHashSet()));
        return errors;
    }

    /// <summary>The document to sign, or null when the link is dead or no details are held for this browser.</summary>
    public async Task<ReviewPage?> ReviewAsync(string token, string? browserKey, CancellationToken cancellationToken)
    {
        if (await PrepareAsync(token, browserKey, cancellationToken).ConfigureAwait(false) is not { } page
            || await drafts.ReadAsync(token, browserKey, cancellationToken).ConfigureAwait(false) is not { } draft)
        {
            return null;
        }

        var performer = draft.Performer.Normalized();
        var problems = CheckDetails(page, performer).ToList();
        CheckProducerText(problems, page.Invitation);
        var document = Document(page, performer, draft.Addendum, time.GetUtcNow().UtcDateTime);
        var shown = page.Version + JsonSerializer.Serialize(performer);
        return new ReviewPage(page, draft, document, problems,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(shown))));
    }

    /// <summary>
    /// Validates the signature and everything it covers, generates the PDF, and records the submission in one
    /// step. On success the result's identifier is the submission's.
    /// </summary>
    public async Task<Result> SubmitAsync(
        string token, string? browserKey, SubmissionRequest request, CancellationToken cancellationToken)
    {
        if (await invitations.FindOpenAsync(token, cancellationToken).ConfigureAwait(false) is not { } open)
        {
            return Result.NotFound;
        }

        if (await ReviewAsync(token, browserKey, cancellationToken).ConfigureAwait(false) is not { } review)
        {
            return Result.Invalid(SignatureField, "Your details are no longer saved. Enter them again.");
        }

        var errors = review.Problems.ToList();
        var addendum = TextRules.NormalizeBlock(request.Addendum);
        var before = errors.Count;
        TextRules.CheckBlock(errors, AddendumField, "The addendum", addendum, RecordContent.MaxAddendum);
        if (errors.Count == before)
        {
            PdfFonts.Check(errors, AddendumField, "The addendum", addendum.Split('\n'));
        }

        if (!request.AcceptsDataHandling || !request.Attests)
        {
            errors.Add(new(AgreementField, "Accept the data handling statement and certify the attestation."));
        }

        if (request.ReviewedVersion != review.Version)
        {
            errors.Add(new(SignatureField,
                "The document changed since you opened it. Review it, then sign again."));
        }

        var (signature, problem) = SignatureProcessor.Process(request.Signature);
        if (signature is null)
        {
            // The processor names a problem whenever it returns no signature.
            errors.Add(new(SignatureField, problem!));
        }

        if (errors.Count > 0)
        {
            return Result.Invalid(errors);
        }

        // A missing signature added an error, and errors returned above.
        return await StoreAsync(token, open.ParticipationId, review, addendum, signature!, request, cancellationToken)
            .ConfigureAwait(false);
    }

    // The preview and the signed record are built the same way, so they cannot differ in what they hold.
    private static SubmissionSnapshot Document(
        SigningPage page, PerformerDetails performer, string addendum, DateTime signedUtc) => new()
        {
            Producers = page.Invitation.Producers,
            Production = page.Invitation.Production,
            Performer = performer,
            StatementVersion = Statements.Version,
            DataHandling = page.DataHandling,
            Attestation = page.Attestation,
            Addendum = addendum,
            SignedUtc = signedUtc,
        };

    private async Task<Result> StoreAsync(
        string token,
        Guid participationId,
        ReviewPage review,
        string addendum,
        Signature signature,
        SubmissionRequest request,
        CancellationToken cancellationToken)
    {
        var page = review.Signing;
        var now = time.GetUtcNow().UtcDateTime;
        var performer = review.Document.Performer;
        var owned = page.Images.Where(i => i.Mine).Select(i => i.Kind).ToHashSet();
        var staged = (await db.StagedImages.AsNoTracking().Where(i => i.ParticipationId == participationId)
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .Where(i => owned.Contains(i.Kind)).ToList();
        var submissionId = Guid.NewGuid();
        var snapshot = Document(page, performer, addendum, now);

        var photos = new Dictionary<DocumentKind, byte[]>();
        foreach (var image in staged)
        {
            photos[Kind(image.Kind)] = await files.ReadAsync(image.FileId, cancellationToken).ConfigureAwait(false);
        }

        var link = $"{options.Value.PublicBaseUrl?.TrimEnd('/')}/record/{submissionId:D}";
        var pdf = RecordPdf.Create(submissionId, link, snapshot, photos, signature.Samples);

        // New files are removed unless the transaction that names them commits.
        var written = new List<Guid>();
        var kept = false;
        try
        {
            var signatureFile = await files.SaveAsync(signature.Png, cancellationToken).ConfigureAwait(false);
            written.Add(signatureFile);
            var pdfFile = await files.SaveAsync(pdf, cancellationToken).ConfigureAwait(false);
            written.Add(pdfFile);

            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var current = await db.StagedImages.Where(i => i.ParticipationId == participationId)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            // An image replaced or adjusted meanwhile was not what the performer signed.
            if (staged.Any(s => !current.Any(c => c.Id == s.Id && c.FileId == s.FileId)))
            {
                return Result.Invalid(SignatureField, "A photo changed while you were submitting. Review it, then sign again.");
            }

            if (await invitations.FindOpenAsync(token, cancellationToken).ConfigureAwait(false) is not { } open
                || open.ParticipationId != participationId)
            {
                return Result.NotFound;
            }

            var held = await db.StagedDetails.SingleOrDefaultAsync(d => d.ParticipationId == participationId, cancellationToken)
                .ConfigureAwait(false);
            // Details changed meanwhile, in another tab, were not what the performer signed.
            if (held is not null && held.DataProtected != review.Draft.Stored)
            {
                return Result.Invalid(SignatureField, "Your details changed while you were submitting. Review them, then sign again.");
            }

            var issuer = await db.Invitations
                .Where(i => i.ParticipationId == participationId && i.UsedUtc == null && i.RevokedUtc == null)
                .Select(i => i.IssuedByUserId).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);

            // Only one of two concurrent submissions finds the invitation unused.
            var used = await db.Invitations
                .Where(i => i.ParticipationId == participationId && i.UsedUtc == null && i.RevokedUtc == null)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.UsedUtc, now), cancellationToken).ConfigureAwait(false);
            if (used == 0)
            {
                return Result.NotFound;
            }

            var participation = await db.Participations.SingleAsync(p => p.Id == participationId, cancellationToken)
                .ConfigureAwait(false);
            participation.State = ParticipationState.Submitted;
            var emailed = participation.MessageId;
            participation.EmailProtected = null;
            participation.MessageId = null;
            var version = await db.Submissions.CountAsync(s => s.ParticipationId == participationId, cancellationToken)
                .ConfigureAwait(false) + 1;
            db.Submissions.Add(new Submission
            {
                Id = submissionId,
                ParticipationId = participationId,
                Version = version,
                SnapshotProtected = cipher.Protect(JsonSerializer.Serialize(snapshot), SnapshotContext(submissionId)),
                SignedUtc = now,
                PerformerUserId = request.AccountId,
            });
            if (request is { AccountId: { } accountId, SaveDetails: true })
            {
                await KeepDetailsAsync(accountId, performer, now, cancellationToken).ConfigureAwait(false);
            }

            foreach (var image in staged)
            {
                AddDocument(submissionId, Kind(image.Kind), image.FileId, image.Size, image.Sha256);
            }

            AddDocument(submissionId, DocumentKind.Signature, signatureFile, signature.Png.Length, Digest(signature.Png));
            db.GeneratedPdfs.Add(new GeneratedPdf
            {
                Id = Guid.NewGuid(),
                SubmissionId = submissionId,
                FileId = pdfFile,
                Sha256 = Digest(pdf),
                CreatedUtc = now,
            });
            db.StagedImages.RemoveRange(current);
            if (held is not null)
            {
                db.StagedDetails.Remove(held);
            }

            var production = await db.Productions.SingleAsync(p => p.Id == participation.ProductionId, cancellationToken)
                .ConfigureAwait(false);
            production.LastUpdateUtc = now;
            audit.Add(null, "submission.created", nameof(Submission), submissionId);
            if (issuer is { } member && emailed is { } message)
            {
                await mailer.NotifySubmittedAsync(production.Id, member, message, cancellationToken)
                    .ConfigureAwait(false);
            }
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            kept = true;

            var documents = staged.Select(s => s.FileId).ToHashSet();
            foreach (var leftover in current.SelectMany(c => new[] { c.FileId, c.SourceFileId }).Where(f => !documents.Contains(f)))
            {
                files.Delete(leftover);
            }

            return Result.Ok(submissionId);
        }
        finally
        {
            if (!kept)
            {
                written.ForEach(files.Delete);
            }
        }
    }

    /// <summary>
    /// The record for a member of any of the production's companies, otherwise null. Without a version
    /// number the newest is shown.
    /// </summary>
    public async Task<RecordView?> GetAsync(
        Guid userId, Guid productionId, Guid participationId, int? version, CancellationToken cancellationToken)
    {
        if (await FindAsync(userId, productionId, participationId, version, cancellationToken).ConfigureAwait(false)
            is not var (production, submission))
        {
            return null;
        }

        var versions = await db.Submissions.AsNoTracking().Where(s => s.ParticipationId == participationId)
            .OrderByDescending(s => s.Version)
            .Select(s => new RecordVersion(s.Version, s.SignedUtc, s.RejectedUtc != null))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var kinds = await db.Documents.AsNoTracking().Where(d => d.SubmissionId == submission.Id)
            .Select(d => d.Kind).ToListAsync(cancellationToken).ConfigureAwait(false);
        var hasPdf = await db.GeneratedPdfs.AnyAsync(p => p.SubmissionId == submission.Id, cancellationToken)
            .ConfigureAwait(false);
        var snapshot = Snapshot(cipher, submission);
        var state = await db.Participations.Where(p => p.Id == participationId).Select(p => p.State)
            .SingleAsync(cancellationToken).ConfigureAwait(false);
        var entity = await db.Productions.AsNoTracking().SingleAsync(p => p.Id == productionId, cancellationToken)
            .ConfigureAwait(false);
        var current = submission.Version == versions[0].Version && state == ParticipationState.Submitted;
        var manage = current && production.CanEdit && !production.Archived;
        var now = current ? await invitations.CurrentAsync(entity, cancellationToken).ConfigureAwait(false) : null;
        var reviewer = submission.ReviewedByUserId is { } reviewerId
            ? await db.Users.Where(u => u.Id == reviewerId).Select(u => u.Email)
                .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false) ?? "a former member"
            : null;

        audit.Add(userId, "submission.viewed", nameof(Submission), submission.Id);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new RecordView(submission.Id, production.Details.Title, snapshot, kinds.Order().ToList(), hasPdf)
        {
            Version = submission.Version,
            Versions = versions,
            ReviewedUtc = submission.ReviewedUtc,
            Reviewer = reviewer,
            RejectedUtc = submission.RejectedUtc,
            RejectionReason = submission.RejectionReasonProtected is { } reason
                ? cipher.Unprotect(reason, ReviewService.ReasonContext(submission.Id))
                : null,
            CanMarkReviewed = manage && submission.ReviewedUtc is null,
            CanRequestResubmission = manage,
            ProducerSuspended = production.Suspended,
            Differences = now is null ? [] : ReviewService.Differences(snapshot, now),
            Problems = now?.Production.OriginalDate is { } date ? snapshot.Performer.ProblemsFor(date) : [],
        };
    }

    public async Task<RecordFile?> ReadImageAsync(
        Guid userId, Guid productionId, Guid participationId, int? version, DocumentKind kind,
        CancellationToken cancellationToken)
    {
        if (await FindAsync(userId, productionId, participationId, version, cancellationToken).ConfigureAwait(false)
            is not var (_, submission))
        {
            return null;
        }

        var document = await db.Documents.AsNoTracking()
            .SingleOrDefaultAsync(d => d.SubmissionId == submission.Id && d.Kind == kind, cancellationToken)
            .ConfigureAwait(false);
        if (document is null)
        {
            return null;
        }

        var content = await files.ReadAsync(document.FileId, cancellationToken).ConfigureAwait(false);
        audit.Add(userId, "document.viewed", nameof(Submission), submission.Id);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new RecordFile(content, kind == DocumentKind.Signature ? "image/png" : "image/jpeg", null);
    }

    public async Task<RecordFile?> ReadPdfAsync(
        Guid userId, Guid productionId, Guid participationId, int? version, CancellationToken cancellationToken) =>
        await FindAsync(userId, productionId, participationId, version, cancellationToken).ConfigureAwait(false)
            is var (_, submission)
            ? await PdfAsync(userId, submission.Id, cancellationToken).ConfigureAwait(false)
            : null;

    /// <summary>The public details of a record, as signed, or null when there is no such record.</summary>
    public async Task<RecordSummary?> GetSummaryAsync(Guid submissionId, CancellationToken cancellationToken)
    {
        var submission = await db.Submissions.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == submissionId, cancellationToken).ConfigureAwait(false);
        if (submission is null)
        {
            return null;
        }

        var productionId = await db.Participations.Where(p => p.Id == submission.ParticipationId)
            .Select(p => p.ProductionId).SingleAsync(cancellationToken).ConfigureAwait(false);
        var snapshot = Snapshot(cipher, submission);
        return new RecordSummary(
            productionId, snapshot.Production.Title, snapshot.Production.OriginalDate, snapshot.Producers[0].LegalName);
    }

    /// <summary>The performer's own PDF. The caller must have checked the performer's receipt.</summary>
    public Task<RecordFile?> ReadReceiptPdfAsync(Guid submissionId, CancellationToken cancellationToken) =>
        PdfAsync(null, submissionId, cancellationToken);

    /// <summary>Deletes separate image files past their period and returns how many (REQ-IMG-7).</summary>
    public async Task<int> RemoveOriginalsAsync(CancellationToken cancellationToken)
    {
        var cutoff = time.GetUtcNow().UtcDateTime.AddDays(-options.Value.OriginalImageDays);
        var due = await db.Documents
            .Where(d => db.Submissions.Any(s => s.Id == d.SubmissionId && s.SignedUtc < cutoff))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        db.Documents.RemoveRange(due);
        foreach (var submissionId in due.Select(d => d.SubmissionId).Distinct())
        {
            audit.Add(null, "documents.removed", nameof(Submission), submissionId);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        foreach (var document in due)
        {
            files.Delete(document.FileId);
        }

        return due.Count;
    }

    private async Task KeepDetailsAsync(
        Guid userId, PerformerDetails performer, DateTime now, CancellationToken cancellationToken)
    {
        var row = await db.PerformerProfiles.SingleOrDefaultAsync(p => p.UserId == userId, cancellationToken)
            .ConfigureAwait(false);
        if (row is null)
        {
            row = new PerformerProfile { UserId = userId, DetailsProtected = "" };
            db.PerformerProfiles.Add(row);
        }

        row.DetailsProtected = cipher.Protect(
            JsonSerializer.Serialize(performer), PerformerAccountService.DetailsContext(userId));
        row.UpdatedUtc = now;
        audit.Add(userId, "profile.saved", nameof(PerformerProfile), userId);
    }

    internal async Task<RecordFile?> PdfAsync(Guid? userId, Guid submissionId, CancellationToken cancellationToken)
    {
        var found = await db.GeneratedPdfs.AsNoTracking().Where(p => p.SubmissionId == submissionId)
            .Join(db.Submissions, p => p.SubmissionId, s => s.Id, (p, s) => new { p.FileId, s.ParticipationId, s.SignedUtc })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (found is null)
        {
            return null;
        }

        var content = await files.ReadAsync(found.FileId, cancellationToken).ConfigureAwait(false);
        audit.Add(userId, "pdf.downloaded", nameof(Submission), submissionId);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        // Identifiers and a time only: the name holds no personal data (REQ-PDF-6).
        var name = string.Create(CultureInfo.InvariantCulture,
            $"{found.ParticipationId:D}_{found.SignedUtc:yyyyMMdd'T'HHmmssfff'Z'}.pdf");
        return new RecordFile(content, "application/pdf", name);
    }

    private async Task<(ProductionView Production, Submission Submission)?> FindAsync(
        Guid userId, Guid productionId, Guid participationId, int? version, CancellationToken cancellationToken)
    {
        if (await productions.GetAsync(userId, productionId, cancellationToken).ConfigureAwait(false) is not { } production
            || !await db.Participations
                .AnyAsync(p => p.Id == participationId && p.ProductionId == productionId, cancellationToken)
                .ConfigureAwait(false))
        {
            return null;
        }

        var submission = await db.Submissions.AsNoTracking()
            .Where(s => s.ParticipationId == participationId && (version == null || s.Version == version))
            .OrderByDescending(s => s.Version).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return submission is null ? null : (production, submission);
    }

    // Details saved before the printability rule existed would otherwise be lost from the record.
    private static void CheckProducerText(List<ValidationError> errors, OpenInvitation invitation)
    {
        var producerErrors = new List<ValidationError>();
        foreach (var producer in invitation.Producers)
        {
            PrintableDetails.Check(producerErrors, producer);
        }

        PrintableDetails.Check(producerErrors, invitation.Production);
        if (producerErrors.Count > 0)
        {
            errors.Add(new(SignatureField,
                "The producer's details have characters that cannot be printed. Ask the producer to correct them."));
        }
    }

    internal static SubmissionSnapshot Snapshot(EnvelopeCipher cipher, Submission submission) =>
        JsonSerializer.Deserialize<SubmissionSnapshot>(
            // Stored snapshots are never JSON null.
            cipher.Unprotect(submission.SnapshotProtected, SnapshotContext(submission.Id)))!;

    private void AddDocument(Guid submissionId, DocumentKind kind, Guid fileId, long size, string sha256) =>
        db.Documents.Add(new Document
        {
            Id = Guid.NewGuid(),
            SubmissionId = submissionId,
            Kind = kind,
            FileId = fileId,
            Size = size,
            Sha256 = sha256,
        });

    private static DocumentKind Kind(ImageKind kind) => kind switch
    {
        ImageKind.IdFront => DocumentKind.IdFront,
        ImageKind.IdBack => DocumentKind.IdBack,
        _ => DocumentKind.Face,
    };

    private static string Digest(byte[] content) => Convert.ToHexString(SHA256.HashData(content));

    private static string SnapshotContext(Guid id) => $"submission:{id:D}:snapshot";
}
