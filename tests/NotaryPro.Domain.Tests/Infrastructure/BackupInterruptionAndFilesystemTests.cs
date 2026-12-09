using System.Security.Cryptography;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

/// <summary>
/// M9: interruption and filesystem-failure scenarios for local backup/restore.
/// Leftovers from a crashed run stay inert (every run mints a fresh GUID temp
/// name), and every filesystem error fails closed: the destination bytes stay
/// unchanged, no staging leaks, and no pre-restore swap happens
/// (Agents.md §4 / SEC-05). Windows sharing violations and Linux advisory
/// flocks both surface as <see cref="IOException"/> through FileStream opens,
/// so the assertions stay platform-neutral.
/// </summary>
public sealed class BackupInterruptionAndFilesystemTests
{
    private const string Key = "Synthetic-Only-Backup-Restore-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task StaleLeftovers_FromCrashedRuns_DoNotBlockLaterBackupOrRestore()
    {
        var root = NewDirectory();
        try
        {
            // Two directories model a removable medium (media/) feeding the
            // workspace disk (workspace/): restore stages beside the destination.
            var mediaDir = Path.Combine(root, "media");
            var workspaceDir = Path.Combine(root, "workspace");
            Directory.CreateDirectory(mediaDir);
            Directory.CreateDirectory(workspaceDir);
            var sourcePath = Path.Combine(mediaDir, "office.db");
            var backupPath = Path.Combine(mediaDir, "office-backup.db.enc");
            var destinationPath = Path.Combine(workspaceDir, "office.db");

            using (var source = new SqliteOfficeDatabase(sourcePath, Key))
                await source.InitializeAsync(CancellationToken);
            using (var destination = new SqliteOfficeDatabase(destinationPath, Key))
                await destination.InitializeAsync(CancellationToken);

            // The exact temp names a crashed backup/restore leaves behind,
            // including their WAL sidecars. A later run never lists them: each
            // run derives its temp path from a fresh GUID.
            var staleBackupPartial = Path.Combine(
                mediaDir, $".{Path.GetFileName(backupPath)}.{Guid.NewGuid():N}.partial");
            var staleRestorePartial = Path.Combine(
                workspaceDir, $".{Path.GetFileName(destinationPath)}.{Guid.NewGuid():N}.restore-partial");
            File.WriteAllText(staleBackupPartial, "interrupted-backup-temp");
            File.WriteAllText(staleBackupPartial + "-wal", "interrupted-backup-temp-wal");
            File.WriteAllText(staleRestorePartial, "interrupted-restore-staging");
            File.WriteAllText(staleRestorePartial + "-wal", "interrupted-restore-staging-wal");
            var staleArtifacts = new[]
            {
                staleBackupPartial,
                staleBackupPartial + "-wal",
                staleRestorePartial,
                staleRestorePartial + "-wal",
            };
            var staleHashes = new Dictionary<string, string>();
            foreach (var artifact in staleArtifacts)
                staleHashes[artifact] = await HashFileAsync(artifact);
            var destinationHash = await HashFileAsync(destinationPath);

            // A later run must succeed across the leftovers ...
            using (var source = new SqliteOfficeDatabase(sourcePath, Key))
            {
                await source.InitializeAsync(CancellationToken);
                await source.CreateEncryptedBackupAsync(backupPath, CancellationToken);
            }

            var restoreInfo = await SqliteBackupRestoreService.RestoreEncryptedBackupAsync(
                backupPath, destinationPath, Key, CancellationToken);

            Assert.True(File.Exists(backupPath));
            Assert.NotNull(restoreInfo.PreservedPreviousDatabasePath);
            Assert.Single(Directory.GetFiles(workspaceDir, "*.pre-restore-*"));
            AssertDestinationStillOpens(destinationPath);

            // ... without consuming, repairing or deleting the crashed artifacts:
            // they stay byte-identical and inert.
            foreach (var artifact in staleArtifacts)
            {
                Assert.True(File.Exists(artifact));
                Assert.Equal(staleHashes[artifact], await HashFileAsync(artifact));
            }

            // Only the stale artifacts remain — the fresh runs published their
            // results and cleaned their own temp files.
            Assert.Equal(2, Directory.GetFiles(mediaDir, ".*.partial*").Length);
            Assert.Equal(2, Directory.GetFiles(workspaceDir, ".*.restore-partial*").Length);
        }
        finally { DeleteDirectory(root); }
    }

    [Fact]
    public async Task Restore_WhenDestinationIsHeldExclusive_FailsClosedWithoutTouchingIt()
    {
        var dir = NewDirectory();
        try
        {
            var (backupPath, destinationPath, destinationHash) =
                await CreateBackupAndDestinationAsync(dir);

            // A backup service, indexer or editor holding the live file must
            // make restore fail closed (Windows sharing violation / Linux flock)
            // instead of silently replacing a database somebody is using.
            using (new FileStream(destinationPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                _ = await Assert.ThrowsAnyAsync<IOException>(() =>
                    SqliteBackupRestoreService.RestoreEncryptedBackupAsync(
                        backupPath, destinationPath, Key, CancellationToken));
            }

            Assert.Equal(destinationHash, await HashFileAsync(destinationPath));
            AssertDestinationStillOpens(destinationPath);
            AssertNoStagingLeftovers(dir);
            Assert.Empty(Directory.GetFiles(dir, "*.pre-restore-*"));
        }
        finally { DeleteDirectory(dir); }
    }

    [Fact]
    public async Task Restore_WhenBackupSourceIsHeldExclusive_FailsBeforeCreatingStaging()
    {
        var dir = NewDirectory();
        try
        {
            var (backupPath, destinationPath, destinationHash) =
                await CreateBackupAndDestinationAsync(dir);
            var backupHash = await HashFileAsync(backupPath);

            // The source hash guard opens the backup before any staging file is
            // minted, so a locked medium fails fast with nothing left behind.
            using (new FileStream(backupPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                _ = await Assert.ThrowsAnyAsync<IOException>(() =>
                    SqliteBackupRestoreService.RestoreEncryptedBackupAsync(
                        backupPath, destinationPath, Key, CancellationToken));
            }

            Assert.Equal(backupHash, await HashFileAsync(backupPath));
            Assert.Equal(destinationHash, await HashFileAsync(destinationPath));
            AssertDestinationStillOpens(destinationPath);
            AssertNoStagingLeftovers(dir);
            Assert.Empty(Directory.GetFiles(dir, "*.pre-restore-*"));
        }
        finally { DeleteDirectory(dir); }
    }

    [Fact]
    public async Task Restore_WhenDestinationHasPlantedWalSidecar_IsRefusedAndKeepsBothFiles()
    {
        var dir = NewDirectory();
        try
        {
            var (backupPath, destinationPath, _) =
                await CreateBackupAndDestinationAsync(dir);

            // Uncheckpointed WAL bytes next to the destination mean the live
            // database may hold newer state than the backup: restore must
            // refuse rather than guess (the operator inspects the sidecar).
            var plantedWal = destinationPath + "-wal";
            const string plantedWalContent = "stale-wal-data-from-interrupted-checkpoint";
            File.WriteAllText(plantedWal, plantedWalContent);
            var destinationHashBefore = await HashFileAsync(destinationPath);

            var error = await Assert.ThrowsAsync<IOException>(() =>
                SqliteBackupRestoreService.RestoreEncryptedBackupAsync(
                    backupPath, destinationPath, Key, CancellationToken));

            Assert.Contains("WAL sidecar", error.Message, StringComparison.Ordinal);
            // Byte-identity proves the destination was never opened for write;
            // the planted sidecar itself survives for the operator to inspect.
            Assert.Equal(destinationHashBefore, await HashFileAsync(destinationPath));
            Assert.Equal(plantedWalContent, await File.ReadAllTextAsync(plantedWal));
            AssertNoStagingLeftovers(dir);
            Assert.Empty(Directory.GetFiles(dir, "*.pre-restore-*"));
        }
        finally { DeleteDirectory(dir); }
    }

    [Fact]
    public async Task Backup_RefusesToOverwriteExistingBackup_AndLeavesItUntouched()
    {
        var dir = NewDirectory();
        try
        {
            var databasePath = Path.Combine(dir, "office.db");
            var backupPath = Path.Combine(dir, "office-backup.db.enc");
            using var database = new SqliteOfficeDatabase(databasePath, Key);
            await database.InitializeAsync(CancellationToken);

            var first = await database.CreateEncryptedBackupAsync(backupPath, CancellationToken);
            var backupHash = await HashFileAsync(backupPath);

            var error = await Assert.ThrowsAsync<IOException>(() =>
                database.CreateEncryptedBackupAsync(backupPath, CancellationToken));
            Assert.Contains("Refusing to overwrite", error.Message, StringComparison.Ordinal);
            Assert.Equal(backupHash, await HashFileAsync(backupPath));
            Assert.Equal(first.Sha256, backupHash);
            Assert.Empty(Directory.GetFiles(dir, ".*.partial*"));

            // The refusal happens inside the serialized gate, so the next backup
            // to a fresh path must still run — the gate was released.
            var secondPath = Path.Combine(dir, "office-backup-second.db.enc");
            var second = await database.CreateEncryptedBackupAsync(secondPath, CancellationToken);
            Assert.True(File.Exists(second.FilePath));
            Assert.Equal(second.Sha256, await HashFileAsync(secondPath));
        }
        finally { DeleteDirectory(dir); }
    }

    [Fact]
    public async Task Backup_WhenTokenAlreadyCancelled_LeavesNoArtifacts_AndGateStaysUsable()
    {
        var dir = NewDirectory();
        try
        {
            var databasePath = Path.Combine(dir, "office.db");
            var cancelledPath = Path.Combine(dir, "cancelled.db.enc");
            using var database = new SqliteOfficeDatabase(databasePath, Key);
            await database.InitializeAsync(CancellationToken);

            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                database.CreateEncryptedBackupAsync(cancelledPath, cancellation.Token));

            Assert.False(File.Exists(cancelledPath));
            Assert.Empty(Directory.GetFiles(dir, ".*.partial*"));

            // Cancellation before the gate was acquired must leave the gate
            // fully usable for the next scheduled backup.
            var info = await database.CreateEncryptedBackupAsync(
                Path.Combine(dir, "after-cancel.db.enc"), CancellationToken);
            Assert.True(File.Exists(info.FilePath));
        }
        finally { DeleteDirectory(dir); }
    }

    /// <summary>Small fixture: one backup plus an already-existing valid destination.</summary>
    private static async Task<(string BackupPath, string DestinationPath, string DestinationHash)>
        CreateBackupAndDestinationAsync(string dir)
    {
        var sourcePath = Path.Combine(dir, "source.db");
        var backupPath = Path.Combine(dir, "backup.db");
        var destinationPath = Path.Combine(dir, "destination.db");

        using (var source = new SqliteOfficeDatabase(sourcePath, Key))
        {
            await source.InitializeAsync(CancellationToken);
            await source.CreateEncryptedBackupAsync(backupPath, CancellationToken);
        }

        using (var destination = new SqliteOfficeDatabase(destinationPath, Key))
            await destination.InitializeAsync(CancellationToken);

        return (backupPath, destinationPath, await HashFileAsync(destinationPath));
    }

    private static void AssertDestinationStillOpens(string destinationPath)
    {
        using var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(destinationPath, Key);
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        var version = Convert.ToString(
            command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(SqliteOfficeDatabase.CurrentSchemaVersion.ToString(), version);
    }

    private static void AssertNoStagingLeftovers(string dir)
    {
        Assert.Empty(Directory.GetFiles(dir, "*restore-partial*"));
        Assert.Empty(Directory.GetFiles(dir, "*.partial"));
    }

    private static async Task<string> HashFileAsync(string path)
    {
        var bytes = await File.ReadAllBytesAsync(path);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    private static string NewDirectory()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"sdcopn-m9-interrupt-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void DeleteDirectory(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup of temp artifacts.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
