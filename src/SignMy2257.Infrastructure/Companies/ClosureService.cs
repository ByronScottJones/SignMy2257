using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Productions;
using SignMy2257.Infrastructure.Security;
using SignMy2257.Infrastructure.Storage;

namespace SignMy2257.Infrastructure.Companies;

/// <summary>A company as its owner sees it while deciding on, or going through, closure.</summary>
public sealed record ClosureStatus(string Company, int Productions, int Records, CompanyClosure? Closure);

/// <summary>A closed company the server still holds files for.</summary>
public sealed record ClosedCompany(Guid OrgId, string Company, DateTime ClosedUtc, DateTime ExpiresUtc);

/// <summary>The ZIP an owner downloads before confirming.</summary>
public sealed record ClosureDownload(Guid OrgId, string FileName);

/// <summary>Closing a company and putting it back (REQ-DATA-7).</summary>
public sealed class ClosureService(
    AppDbContext db,
    DataDirectory data,
    EnvelopeCipher cipher,
    EncryptedFileStore files,
    AuditLog audit,
    RecordExportService exports,
    DeletionService deletions,
    TimeProvider time,
    IOptions<SignMyOptions> options,
    ILogger<ClosureService> logger)
{
    private const string ZipName = "records.zip.bin";
    private const string SqlName = "restore.sql.bin";
    private const string Field = "Closure";

    /// <summary>A preparation that has not finished after this long was interrupted.</summary>
    public static readonly TimeSpan PreparationLimit = TimeSpan.FromHours(1);

    /// <summary>The company's state, or null when the user is not one of its owners.</summary>
    public async Task<ClosureStatus?> GetAsync(Guid userId, Guid orgId, CancellationToken cancellationToken)
    {
        if (!await IsOwnerAsync(userId, orgId, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var name = await NameAsync(orgId, cancellationToken).ConfigureAwait(false);
        var productions = Primary(orgId);
        var records = await db.Submissions.CountAsync(
            s => db.Participations.Any(p => p.Id == s.ParticipationId && productions.Contains(p.ProductionId)),
            cancellationToken).ConfigureAwait(false);
        var closure = await db.CompanyClosures.AsNoTracking()
            .SingleOrDefaultAsync(c => c.OrgId == orgId, cancellationToken).ConfigureAwait(false);
        return new ClosureStatus(
            name, await productions.CountAsync(cancellationToken).ConfigureAwait(false), records, closure);
    }

    /// <summary>Makes the company read-only, then writes its ZIP and SQL.</summary>
    public async Task<Result> RequestAsync(Guid userId, Guid orgId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await IsOwnerAsync(userId, orgId, cancellationToken).ConfigureAwait(false))
            {
                return Result.NotFound;
            }

            if (await db.IsClosingAsync(orgId, cancellationToken).ConfigureAwait(false))
            {
                return Result.Invalid(Field, "This company is already marked for closure.");
            }

            db.CompanyClosures.Add(new CompanyClosure
            {
                OrgId = orgId,
                RequestedByUserId = userId,
                RequestedUtc = now,
                ExpiresUtc = now.AddDays(options.Value.RetentionDays),
            });
            audit.Add(userId, "company.closure-requested", nameof(ProducerOrg), orgId);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        var ready = false;
        try
        {
            var before = await ClosureSql.FingerprintAsync(db, orgId, cancellationToken).ConfigureAwait(false);
            var expires = await WriteFilesAsync(orgId, now, cancellationToken).ConfigureAwait(false);
            if (before != await ClosureSql.FingerprintAsync(db, orgId, cancellationToken).ConfigureAwait(false))
            {
                return Result.Invalid(Field, "Records changed while the files were being made. Try again.");
            }

            var closure = await db.CompanyClosures.SingleAsync(c => c.OrgId == orgId, cancellationToken)
                .ConfigureAwait(false);
            closure.Fingerprint = before;
            closure.ExpiresUtc = expires;
            closure.ReadyUtc = time.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            ready = true;
            return Result.Ok(orgId);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            logger.LogError(ex, "Preparing the closure of company {OrgId} failed", orgId);
            return Result.Invalid(Field, "The files could not be made, so the company was not marked for closure.");
        }
        finally
        {
            // A company is never left read-only without files to download.
            if (!ready)
            {
                db.ChangeTracker.Clear();
                await RemovePendingAsync(orgId, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Records the download in the audit log, or null when the user may not have it.</summary>
    public async Task<ClosureDownload?> PrepareDownloadAsync(Guid userId, Guid orgId, CancellationToken cancellationToken)
    {
        if (!await IsOwnerAsync(userId, orgId, cancellationToken).ConfigureAwait(false)
            || await db.CompanyClosures.AsNoTracking()
                .SingleOrDefaultAsync(c => c.OrgId == orgId, cancellationToken).ConfigureAwait(false)
                is not { ReadyUtc: not null, ConfirmedUtc: null, RequestedUtc: var requested })
        {
            return null;
        }

        var productions = Primary(orgId);
        var submissions = await db.Submissions
            .Where(s => db.Participations.Any(p => p.Id == s.ParticipationId && productions.Contains(p.ProductionId)))
            .Select(s => s.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        audit.Add(userId, "company.downloaded", nameof(ProducerOrg), orgId);
        foreach (var id in submissions)
        {
            audit.Add(userId, "pdf.downloaded", nameof(Submission), id);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new ClosureDownload(
            orgId, string.Create(CultureInfo.InvariantCulture, $"{orgId:D}_{requested:yyyyMMdd'T'HHmmssfff'Z'}.zip"));
    }

    /// <summary>Sends the ZIP, then notes that all of it was sent, which confirmation requires.</summary>
    public async Task WriteDownloadAsync(ClosureDownload download, Stream destination, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(download);
        var zip = Open(download.OrgId, ZipName);
        await using (zip.ConfigureAwait(false))
        {
            await zip.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
        }

        var now = time.GetUtcNow().UtcDateTime;
        await db.CompanyClosures.Where(c => c.OrgId == download.OrgId && c.ConfirmedUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.DownloadedUtc, now), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gives up a closure that has not been confirmed.</summary>
    public async Task<Result> CancelAsync(Guid userId, Guid orgId, CancellationToken cancellationToken)
    {
        if (!await IsOwnerAsync(userId, orgId, cancellationToken).ConfigureAwait(false))
        {
            return Result.NotFound;
        }

        audit.Add(userId, "company.closure-cancelled", nameof(ProducerOrg), orgId);
        return await RemovePendingAsync(orgId, cancellationToken).ConfigureAwait(false)
            ? Result.Ok(orgId)
            : Result.NotFound;
    }

    /// <summary>
    /// Removes the company's records and files, keeping the ZIP and SQL. The caller must have confirmed the code.
    /// </summary>
    public async Task<Result> ConfirmAsync(Guid userId, Guid orgId, CancellationToken cancellationToken)
    {
        if (!await IsOwnerAsync(userId, orgId, cancellationToken).ConfigureAwait(false))
        {
            return Result.NotFound;
        }

        // Nothing is removed unless both files can be read from end to end.
        if (!await ReadableAsync(orgId, cancellationToken).ConfigureAwait(false))
        {
            return Result.Invalid(Field, "The closure files cannot be read. Cancel and start again.");
        }

        var doomed = new List<Guid>();
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await IsOwnerAsync(userId, orgId, cancellationToken).ConfigureAwait(false)
                || await db.CompanyClosures.SingleOrDefaultAsync(c => c.OrgId == orgId, cancellationToken)
                    .ConfigureAwait(false) is not { ConfirmedUtc: null } closure)
            {
                return Result.NotFound;
            }

            if (closure.ReadyUtc is null || closure.DownloadedUtc is null)
            {
                return Result.Invalid(Field, "Download the ZIP before confirming.");
            }

            if (closure.Fingerprint
                != await ClosureSql.FingerprintAsync(db, orgId, cancellationToken).ConfigureAwait(false))
            {
                return Result.Invalid(Field,
                    "Records changed after the files were made. Cancel the closure and start again.");
            }

            foreach (var production in await Primary(orgId).ToListAsync(cancellationToken).ConfigureAwait(false))
            {
                doomed.AddRange(await deletions.RemoveAsync(userId, production, null, cancellationToken)
                    .ConfigureAwait(false));
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            // What is left are co-producer places on other companies' productions.
            await db.ProductionProducers.Where(p => p.OrgId == orgId)
                .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            db.ProducerOrgs.Remove(await db.ProducerOrgs.SingleAsync(o => o.Id == orgId, cancellationToken)
                .ConfigureAwait(false));
            var confirmed = time.GetUtcNow().UtcDateTime;
            closure.ConfirmedUtc = confirmed;
            closure.ExpiresUtc = Retention.ClosureFilesUntilUtc(closure.ExpiresUtc, confirmed);
            audit.Add(userId, "company.closed", nameof(ProducerOrg), orgId);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        deletions.DeleteFiles(doomed);
        foreach (var other in Directory.EnumerateFiles(Folder(orgId))
            .Where(f => Path.GetFileName(f) is not (ZipName or SqlName)))
        {
            File.Delete(other);
        }

        return Result.Ok(orgId);
    }

    /// <summary>
    /// Deletes the files of closed companies whose time is up, and gives up closures that were interrupted or
    /// that can no longer be confirmed once their time is up.
    /// </summary>
    public async Task PurgeAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var interrupted = now - PreparationLimit;
        var due = await db.CompanyClosures.AsNoTracking()
            .Where(c => c.ExpiresUtc <= now || (c.ReadyUtc == null && c.RequestedUtc <= interrupted))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var closure in due)
        {
            try
            {
                if (closure.ConfirmedUtc is not null)
                {
                    // The files go first: an interrupted purge is then repeated.
                    DeleteFolder(closure.OrgId);
                    audit.Add(null, "company.closure-purged", nameof(ProducerOrg), closure.OrgId);
                    db.CompanyClosures.Remove(await db.CompanyClosures
                        .SingleAsync(c => c.OrgId == closure.OrgId, cancellationToken).ConfigureAwait(false));
                    await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }
                else if (closure.ReadyUtc is null
                    || closure.Fingerprint
                        != await ClosureSql.FingerprintAsync(db, closure.OrgId, cancellationToken).ConfigureAwait(false))
                {
                    audit.Add(null, "company.closure-cancelled", nameof(ProducerOrg), closure.OrgId);
                    await RemovePendingAsync(closure.OrgId, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DbUpdateException)
            {
                logger.LogError(ex, "Cleanup of closure {OrgId} failed and will retry", closure.OrgId);
                db.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>The closed companies, for the server operator.</summary>
    public async Task<IReadOnlyList<ClosedCompany>> ClosedAsync(CancellationToken cancellationToken)
    {
        var closed = await db.CompanyClosures.AsNoTracking().Where(c => c.ConfirmedUtc != null)
            .OrderBy(c => c.ConfirmedUtc).ToListAsync(cancellationToken).ConfigureAwait(false);
        var found = new List<ClosedCompany>();
        foreach (var closure in closed)
        {
            var script = await ReadScriptAsync(closure.OrgId, cancellationToken).ConfigureAwait(false);
            var name = script.Split('\n').FirstOrDefault(l => l.StartsWith("-- company: ", StringComparison.Ordinal));
            found.Add(new ClosedCompany(
                // The query returns confirmed closures only.
                closure.OrgId, name?["-- company: ".Length..] ?? "", closure.ConfirmedUtc!.Value, closure.ExpiresUtc));
        }

        return found;
    }

    /// <summary>
    /// Runs the SQL and puts the PDFs back, each checked against its recorded hash, then deletes the closure
    /// files. Nothing is restored if any part fails. For the server operator, with the application stopped.
    /// </summary>
    public async Task<Result> RestoreAsync(Guid orgId, CancellationToken cancellationToken)
    {
        if (await db.ProducerOrgs.AnyAsync(o => o.Id == orgId, cancellationToken).ConfigureAwait(false))
        {
            return Result.Invalid(Field, "That company exists, so there is nothing to restore.");
        }

        if (!File.Exists(Path.Combine(Folder(orgId), ZipName)) || !File.Exists(Path.Combine(Folder(orgId), SqlName)))
        {
            return Result.Invalid(Field, "There are no closure files for that company.");
        }

        var restored = new List<Guid>();
        var committed = false;
        try
        {
            var script = await ReadScriptAsync(orgId, cancellationToken).ConfigureAwait(false);
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var command = db.Database.GetDbConnection().CreateCommand();
            await using (command.ConfigureAwait(false))
            {
                command.Transaction = transaction.GetDbTransaction();
                // The script is authenticated: only this service, holding the master key, can have written it.
#pragma warning disable CA2100
                command.CommandText = script;
#pragma warning restore CA2100
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var productions = Primary(orgId);
            var records = await db.Participations.Where(p => productions.Contains(p.ProductionId))
                .Join(db.Submissions, p => p.Id, s => s.ParticipationId, (p, s) => new { p.ProductionId, Submission = s })
                .Join(db.GeneratedPdfs, x => x.Submission.Id, g => g.SubmissionId, (x, g) => new
                {
                    x.ProductionId,
                    x.Submission.ParticipationId,
                    x.Submission.Version,
                    g.FileId,
                    g.Sha256,
                })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            using (var archive = new ZipArchive(Open(orgId, ZipName), ZipArchiveMode.Read))
            {
                foreach (var record in records)
                {
                    var path = Folder(record.ProductionId, "") + ExportedRecord.PathOf(record.ParticipationId, record.Version);
                    if (archive.GetEntry(path) is not { } entry)
                    {
                        return Result.Invalid(Field, $"The ZIP lacks {path}. Nothing was restored.");
                    }

                    using var content = new MemoryStream();
                    using (var stream = entry.Open())
                    {
                        await stream.CopyToAsync(content, cancellationToken).ConfigureAwait(false);
                    }

                    var pdf = content.ToArray();
                    if (Convert.ToHexString(SHA256.HashData(pdf)) != record.Sha256)
                    {
                        return Result.Invalid(Field, $"{path} does not match its recorded hash. Nothing was restored.");
                    }

                    await files.SaveAsync(record.FileId, pdf, cancellationToken).ConfigureAwait(false);
                    restored.Add(record.FileId);
                }
            }

            db.CompanyClosures.RemoveRange(await db.CompanyClosures.Where(c => c.OrgId == orgId)
                .ToListAsync(cancellationToken).ConfigureAwait(false));
            audit.Add(null, "company.restored", nameof(ProducerOrg), orgId);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            committed = true;
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidDataException or IOException
            or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            logger.LogError(ex, "Restoring company {OrgId} failed", orgId);
            return Result.Invalid(Field, $"The company could not be restored ({ex.GetType().Name}). Nothing was changed.");
        }
        finally
        {
            if (!committed)
            {
                restored.ForEach(files.Delete);
            }
        }

        DeleteFolder(orgId);
        return Result.Ok(orgId);
    }

    private static string Folder(Guid productionId, string prefix) => $"{prefix}productions/{productionId:D}/";

    private string Folder(Guid orgId) => Path.Combine(data.Closures, orgId.ToString("D"));

    private static string Context(Guid orgId, string name) => $"closure:{orgId:D}:{name}";

    private ChunkedEncryption.Reader Open(Guid orgId, string name) =>
        new(File.OpenRead(Path.Combine(Folder(orgId), name)), cipher, Context(orgId, name));

    private IQueryable<Guid> Primary(Guid orgId) =>
        db.ProductionProducers.Where(p => p.OrgId == orgId && p.Role == ProducerRole.Primary).Select(p => p.ProductionId);

    private Task<bool> IsOwnerAsync(Guid userId, Guid orgId, CancellationToken cancellationToken) =>
        db.OrgMembers.AnyAsync(
            m => m.OrgId == orgId && m.UserId == userId && m.Role == OrgRole.Owner, cancellationToken);

    private Task<string> NameAsync(Guid orgId, CancellationToken cancellationToken) =>
        db.ProducerOrgs.Where(o => o.Id == orgId).Select(o => o.LegalName).SingleAsync(cancellationToken);

    /// <summary>Writes the ZIP and SQL and returns when they are to be deleted.</summary>
    private async Task<DateTime> WriteFilesAsync(Guid orgId, DateTime now, CancellationToken cancellationToken)
    {
        DeleteFolder(orgId);
        DataDirectory.CreatePrivate(data.Closures);
        DataDirectory.CreatePrivate(Folder(orgId));
        var name = await NameAsync(orgId, cancellationToken).ConfigureAwait(false);
        var ids = await Primary(orgId).ToListAsync(cancellationToken).ConfigureAwait(false);
        var productions = new List<RecordExport>();
        foreach (var id in ids)
        {
            productions.Add(await exports.LoadAsync(id, cancellationToken).ConfigureAwait(false));
        }

        // The files last until the latest date any of these productions would have been deleted, and never less
        // than the minimum. Confirming later moves the minimum with it.
        var expires = Retention.ClosureFilesUntilUtc(
            productions.Count == 0 ? now.AddDays(options.Value.RetentionDays) : productions.Max(p => p.DeletionDueUtc),
            now);
        var kept = "Exported when the company was closed. The server keeps a copy until at least "
            + $"{RecordExport.Date(expires)}.";

        await WriteAsync(orgId, ZipName, async destination =>
        {
            using var archive = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);
            var index = RecordExport.Start("Company records");
            index.Append("<p>").Append(WebUtility.HtmlEncode(name)).Append("</p>\n<p>").Append(kept)
                .Append("</p>\n<p>These files are not encrypted and hold identity documents. Store them securely.</p>\n");
            index.Append(productions.Count == 0 ? "<p>The company had no productions.</p>\n" : "<ul>\n");
            foreach (var production in productions.OrderBy(p => p.Production.Title, StringComparer.OrdinalIgnoreCase))
            {
                index.Append(CultureInfo.InvariantCulture,
                    $"<li><a href=\"{Folder(production.ProductionId, "")}{RecordExport.IndexName}\">")
                    .Append(WebUtility.HtmlEncode(production.Production.Title)).Append("</a></li>\n");
            }

            index.Append(productions.Count == 0 ? "" : "</ul>\n").Append("</body>\n</html>\n");
            RecordExportService.Add(
                archive, RecordExport.IndexName, Encoding.UTF8.GetBytes(index.ToString()), CompressionLevel.Optimal, now);
            foreach (var production in productions)
            {
                await exports.AddAsync(archive, Folder(production.ProductionId, ""), production with { Notice = kept },
                    () => Task.CompletedTask, cancellationToken).ConfigureAwait(false);
            }
        }, cancellationToken).ConfigureAwait(false);

        var script = await ClosureSql.ScriptAsync(db, orgId, name, cancellationToken).ConfigureAwait(false);
        await WriteAsync(orgId, SqlName,
            destination => destination.WriteAsync(Encoding.UTF8.GetBytes(script), cancellationToken).AsTask(),
            cancellationToken).ConfigureAwait(false);
        return expires;
    }

    private async Task WriteAsync(Guid orgId, string name, Func<Stream, Task> write, CancellationToken cancellationToken)
    {
        var path = Path.Combine(Folder(orgId), name);
        var file = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write);
        await using (file.ConfigureAwait(false))
        {
            using var encrypted = new ChunkedEncryption.Writer(file, cipher, Context(orgId, name));
            await write(encrypted).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            encrypted.Complete();
        }

        File.Move(path + ".tmp", path, overwrite: true);
    }

    private async Task<string> ReadScriptAsync(Guid orgId, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(Open(orgId, SqlName), Encoding.UTF8);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> ReadableAsync(Guid orgId, CancellationToken cancellationToken)
    {
        try
        {
            foreach (var name in new[] { ZipName, SqlName })
            {
                var content = Open(orgId, name);
                await using (content.ConfigureAwait(false))
                {
                    await content.CopyToAsync(Stream.Null, cancellationToken).ConfigureAwait(false);
                }
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            logger.LogError(ex, "The closure files of company {OrgId} cannot be read", orgId);
            return false;
        }
    }

    /// <summary>Removes an unconfirmed closure with its files. Saves any audit entry already added.</summary>
    private async Task<bool> RemovePendingAsync(Guid orgId, CancellationToken cancellationToken)
    {
        var closure = await db.CompanyClosures
            .SingleOrDefaultAsync(c => c.OrgId == orgId && c.ConfirmedUtc == null, cancellationToken)
            .ConfigureAwait(false);
        if (closure is null)
        {
            db.ChangeTracker.Clear();
            return false;
        }

        db.CompanyClosures.Remove(closure);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        DeleteFolder(orgId);
        return true;
    }

    private void DeleteFolder(Guid orgId)
    {
        if (Directory.Exists(Folder(orgId)))
        {
            Directory.Delete(Folder(orgId), recursive: true);
        }
    }
}
