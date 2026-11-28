using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Productions;
using SignMy2257.Infrastructure.Storage;

namespace SignMy2257.IntegrationTests;

/// <summary>Stored files and the database rows that name them stay consistent.</summary>
public sealed partial class SubmissionTests
{
    private async Task<T> ServiceAsync<TService, T>(Func<TService, Task<T>> use)
        where TService : notnull
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return await use(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private Task<int> SweepAsync() =>
        ServiceAsync<UnreferencedFiles, int>(sweep => sweep.RemoveAsync(CancellationToken.None));

    private async Task<string> StoredFileAsync(TimeSpan age)
    {
        var store = _app.Services.GetRequiredService<EncryptedFileStore>();
        var path = store.PathFor(await store.SaveAsync(new byte[] { 1 }, CancellationToken.None));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow - age);
        return path;
    }

    private void AgeStoredFiles()
    {
        foreach (var path in StoredFiles())
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-2));
        }
    }

    [Fact]
    public async Task Originals_DatabaseSaveFails_KeepsTheFiles()
    {
        await SubmittedAsync();
        var before = StoredFiles();
        await DatabaseAsync(db => db.Submissions.ExecuteUpdateAsync(
            s => s.SetProperty(x => x.SignedUtc, DateTime.UtcNow.AddDays(-31))));
        await DatabaseAsync(db => db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER refuse BEFORE DELETE ON Documents BEGIN SELECT RAISE(ABORT, 'refused'); END"));

        var remove = () => ServiceAsync<SubmissionService, int>(s => s.RemoveOriginalsAsync(CancellationToken.None));

        await remove.Should().ThrowAsync<DbUpdateException>();
        StoredFiles().Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task UploadCleanup_DatabaseSaveFails_KeepsTheFiles()
    {
        await PrepareAsync();
        var before = StoredFiles();
        await DatabaseAsync(db => db.StagedImages.ExecuteUpdateAsync(
            s => s.SetProperty(i => i.UploadedUtc, DateTime.UtcNow.AddDays(-2))));
        await DatabaseAsync(db => db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER refuse BEFORE DELETE ON StagedImages BEGIN SELECT RAISE(ABORT, 'refused'); END"));

        var cleanUp = () => ServiceAsync<UploadService, int>(s => s.CleanupAsync(CancellationToken.None));

        await cleanUp.Should().ThrowAsync<DbUpdateException>();
        StoredFiles().Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task Backup_FileDeletedWhileCopying_IsInTheCopyAndDeletedAfterwards()
    {
        await SubmittedAsync();
        var store = _app.Services.GetRequiredService<EncryptedFileStore>();
        var document = await DatabaseAsync(db => db.Documents.Select(d => d.FileId).FirstAsync());
        var daily = Path.Combine(_app.Volume.DataPath, "backups", "daily");
        if (Directory.Exists(daily))
        {
            Directory.Delete(daily, recursive: true);
        }

        await using (var scope = _app.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<DatabaseBackup>().RunDaily(() => store.Delete(document));
        }

        var copy = Directory.GetDirectories(daily).Single();
        File.Exists(Path.Combine(copy, "files", Path.GetRelativePath(
            Path.Combine(_app.Volume.DataPath, "files"), store.PathFor(document)))).Should().BeTrue();
        File.Exists(store.PathFor(document)).Should().BeFalse();
    }

    [Fact]
    public async Task FileHold_Overlapping_DeletesOnlyAfterTheLastEnds()
    {
        var path = await StoredFileAsync(TimeSpan.Zero);
        var store = _app.Services.GetRequiredService<EncryptedFileStore>();
        var first = store.HoldDeletions();
        var second = store.HoldDeletions();
        store.Delete(Guid.Parse(Path.GetFileNameWithoutExtension(path)));

        first.Dispose();
        first.Dispose();
        File.Exists(path).Should().BeTrue();
        second.Dispose();

        File.Exists(path).Should().BeFalse();
    }

    [Fact]
    public async Task Sweep_RemovesOnlyOldFilesThatNothingRefersTo()
    {
        // A submitted record, an upload awaiting submission, and a saved image between them use every table.
        var setup = await SubmittedAsync();
        await setup.Owner.SubmitAsync(setup.Performers, "invite-performer", new() { ["Invite.Label"] = "Second" });
        var page = await (await setup.Owner.SubmitAsync(
            setup.Performers, "invite-performer", new() { ["Invite.Label"] = "Third" })).Content.ReadAsStringAsync();
        var link = Regex.Match(page, "value=\"https://signmy.example.com(/invite/[^\"]+)\"").Groups[1].Value;
        var performer = _app.NewBrowser();
        await performer.SignUpAsync(_app, "performer@example.com");
        await performer.SubmitFilesAsync($"{link}/photos/Face", "upload", [], ("photo", TestImages.Jpeg(1200, 800)));
        await performer.SubmitFilesAsync("/profile/saved", "save-Face", [], ("photo", TestImages.Jpeg(1200, 800)));
        (await DatabaseAsync(async db => new[]
        {
            await db.StagedImages.CountAsync(), await db.SavedImages.CountAsync(),
            await db.Documents.CountAsync(), await db.GeneratedPdfs.CountAsync(),
        })).Should().OnlyContain(count => count > 0);
        AgeStoredFiles();
        var referenced = StoredFiles();
        var old = await StoredFileAsync(TimeSpan.FromHours(25));
        var recent = await StoredFileAsync(TimeSpan.FromHours(23));
        var partial = old + ".tmp";
        var unrelated = Path.Combine(_app.Volume.DataPath, "files", "notes.bin");
        foreach (var path in new[] { partial, unrelated })
        {
            await File.WriteAllBytesAsync(path, [1]);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-2));
        }

        var removed = await SweepAsync();

        removed.Should().Be(1);
        StoredFiles().Should().BeEquivalentTo([.. referenced, recent, unrelated]);
    }

    [Fact]
    public async Task Sweep_DatabaseNamesNoFile_KeepsEverything()
    {
        _app.CreateClient();
        var path = await StoredFileAsync(TimeSpan.FromDays(30));

        var removed = await SweepAsync();

        removed.Should().Be(0);
        File.Exists(path).Should().BeTrue();
    }

    [Fact]
    public async Task Sweep_KnowsEveryColumnThatNamesAFile()
    {
        var columns = await DatabaseAsync(db => Task.FromResult(db.Model.GetEntityTypes()
            .SelectMany(type => type.GetProperties()
                .Where(property => property.Name.EndsWith("FileId", StringComparison.Ordinal))
                .Select(property => $"{type.ClrType.Name}.{property.Name}"))
            .ToList()));

        // A new entry here must also be read by UnreferencedFiles, or its files are deleted.
        columns.Should().BeEquivalentTo(
            "StagedImage.SourceFileId", "StagedImage.FileId", "SavedImage.FileId", "Document.FileId",
            "GeneratedPdf.FileId");
    }
}
