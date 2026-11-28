using System.IO.Compression;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Security;
using SignMy2257.Infrastructure.Storage;

namespace SignMy2257.Infrastructure.Productions;

/// <summary>The download of all a production's records (REQ-DATA-5).</summary>
public sealed class RecordExportService(
    AppDbContext db,
    EnvelopeCipher cipher,
    EncryptedFileStore files,
    AuditLog audit,
    ProductionService productions,
    InvitationService invitations,
    TimeProvider time,
    IOptions<SignMyOptions> options)
{
    /// <summary>
    /// Lists what the download holds and records it in the audit log, or null when the user may not see the
    /// production. Downloading is not an update, so the deletion date does not move.
    /// </summary>
    public async Task<RecordExport?> PrepareAsync(Guid userId, Guid productionId, CancellationToken cancellationToken)
    {
        if (await productions.GetAsync(userId, productionId, cancellationToken).ConfigureAwait(false) is null)
        {
            return null;
        }

        var export = await LoadAsync(productionId, cancellationToken).ConfigureAwait(false);
        audit.Add(userId, "production.downloaded", nameof(Production), productionId);
        foreach (var record in export.Records)
        {
            audit.Add(userId, "pdf.downloaded", nameof(Submission), record.SubmissionId);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return export;
    }

    /// <summary>What a download of the production holds. Callers must already have authorized the reader.</summary>
    internal async Task<RecordExport> LoadAsync(Guid productionId, CancellationToken cancellationToken)
    {
        var production = await db.Productions.AsNoTracking()
            .SingleAsync(p => p.Id == productionId, cancellationToken).ConfigureAwait(false);
        var participations = await db.Participations.AsNoTracking().Where(p => p.ProductionId == productionId)
            .ToDictionaryAsync(p => p.Id, cancellationToken).ConfigureAwait(false);
        var rows = await db.Submissions.AsNoTracking()
            .Where(s => db.Participations.Any(p => p.Id == s.ParticipationId && p.ProductionId == productionId))
            .Join(db.GeneratedPdfs, s => s.Id, p => p.SubmissionId, (s, p) => new { Submission = s, p.FileId })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var records = rows.Select(row =>
        {
            var submission = row.Submission;
            var snapshot = SubmissionService.Snapshot(cipher, submission);
            return new ExportedRecord(
                submission.Id, submission.ParticipationId, submission.Version,
                invitations.Label(participations[submission.ParticipationId]),
                snapshot.LegalName, snapshot.Performer.StageName,
                submission.SignedUtc, submission.ReviewedUtc, submission.RejectedUtc, row.FileId);
        })
            .OrderBy(r => r.LegalName, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.ParticipationId)
            .ThenBy(r => r.Version).ToList();
        var current = await invitations.CurrentAsync(production, cancellationToken).ConfigureAwait(false);

        return new RecordExport(
            productionId, current.Production, current.Producers,
            Retention.DeletionDueUtc(production.LastUpdateUtc, options.Value.RetentionDays),
            time.GetUtcNow().UtcDateTime, records);
    }

    /// <summary>Writes the ZIP one record at a time, so no more than one PDF is held in memory.</summary>
    public async Task WriteAsync(RecordExport export, Stream destination, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(export);
        ArgumentNullException.ThrowIfNull(destination);
        // The ZIP library writes synchronously, which a web response refuses, so it writes to memory that is
        // sent after each entry.
        using var buffer = new ForwardOnlyBuffer();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            await AddAsync(archive, "", export, () => buffer.SendAsync(destination, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
        }

        // Closing the archive wrote its list of entries.
        await buffer.SendAsync(destination, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Adds the production's index page and PDFs under a folder, pausing after each entry.</summary>
    internal async Task AddAsync(
        ZipArchive archive, string folder, RecordExport export, Func<Task> added, CancellationToken cancellationToken)
    {
        Add(archive, folder + RecordExport.IndexName, Encoding.UTF8.GetBytes(export.Index()),
            CompressionLevel.Optimal, export.CreatedUtc);
        await added().ConfigureAwait(false);
        foreach (var record in export.Records)
        {
            var pdf = await files.ReadAsync(record.PdfFileId, cancellationToken).ConfigureAwait(false);
            // A PDF holds compressed images, so compressing it harder gains little.
            Add(archive, folder + record.Path, pdf, CompressionLevel.Fastest, record.SignedUtc);
            await added().ConfigureAwait(false);
        }
    }

    internal static void Add(
        ZipArchive archive, string name, byte[] content, CompressionLevel level, DateTime writtenUtc)
    {
        var entry = archive.CreateEntry(name, level);
        entry.LastWriteTime = new DateTimeOffset(writtenUtc, TimeSpan.Zero);
        using var stream = entry.Open();
        stream.Write(content);
    }

    /// <summary>Collects what is written until it is sent on. It cannot seek, so nothing sent is revisited.</summary>
    private sealed class ForwardOnlyBuffer : Stream
    {
        private readonly MemoryStream _pending = new();

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public async Task SendAsync(Stream destination, CancellationToken cancellationToken)
        {
            await destination.WriteAsync(_pending.GetBuffer().AsMemory(0, (int)_pending.Length), cancellationToken)
                .ConfigureAwait(false);
            _pending.SetLength(0);
        }

        public override void Write(byte[] buffer, int offset, int count) => _pending.Write(buffer, offset, count);
        public override void Write(ReadOnlySpan<byte> buffer) => _pending.Write(buffer);
        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _pending.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
