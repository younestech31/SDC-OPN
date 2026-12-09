using System.Security.Cryptography;
using NotaryPro.Application.Abstractions;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

/// <summary>
/// M9 measurement collection: resource tests read process-wide allocation
/// counters, so the collection opts out of parallelization and xunit runs it
/// alone after every parallel collection has finished.
/// </summary>
[CollectionDefinition("M9 backup measurements", DisableParallelization = true)]
public sealed class M9BackupMeasurements
{
    public const string Name = "M9 backup measurements";
}

/// <summary>
/// M9: memory and disk metrics for a large encrypted database round-trip.
/// Backup and restore must stream the payload (SQLite backup API plus hashed
/// staging) instead of materializing it: the allocation delta of each phase
/// stays strictly below the archive size, which a whole-file in-memory copy
/// could never do. Actual numbers are printed to the CI test log so the bounds
/// can be recalibrated from real runs.
/// </summary>
[Collection(M9BackupMeasurements.Name)]
public sealed class BackupResourceMeasurementTests
{
    private const string Key = "Synthetic-Only-Backup-Restore-Key-2026";
    private const int AttachmentCount = 2;
    private const int PayloadBytesPerAttachment = 16 * 1024 * 1024;
    private static long TotalPayloadBytes => AttachmentCount * (long)PayloadBytesPerAttachment;
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task LargeDatabaseBackupAndRestore_StreamPayload_WithBoundedMemoryAndDiskFootprint()
    {
        var root = Path.Combine(Path.GetTempPath(), $"sdcopn-m9-metrics-{Guid.NewGuid():N}");
        var mediaDir = Path.Combine(root, "media");         // simulated removable medium
        var workspaceDir = Path.Combine(root, "workspace"); // internal disk
        Directory.CreateDirectory(mediaDir);
        Directory.CreateDirectory(workspaceDir);
        var sourcePath = Path.Combine(mediaDir, "office.db");
        var backupPath = Path.Combine(mediaDir, "office-backup.db.enc");
        var destinationPath = Path.Combine(workspaceDir, "office.db");
        var payloads = new List<(Guid Id, byte[] Content, string Digest)>();

        long backupAllocatedBytes = 0;
        long restoreAllocatedBytes = 0;
        long backupSizeBytes = 0;
        string backupSha256 = string.Empty;

        try
        {
            using (var source = new SqliteOfficeDatabase(sourcePath, Key))
            {
                await source.InitializeAsync(CancellationToken);
                var repository = new SqliteAttachmentRepository(source);

                // Real encrypted attachment bytes: two 16 MiB payloads stored
                // inside the database, what a large local office accumulates.
                for (var index = 0; index < AttachmentCount; index++)
                {
                    var content = GC.AllocateUninitializedArray<byte>(PayloadBytesPerAttachment);
                    RandomNumberGenerator.Fill(content);
                    var digest = Convert.ToHexStringLower(SHA256.HashData(content));
                    var id = Guid.NewGuid();
                    payloads.Add((id, content, digest));
                    await repository.AddAsync(new AttachmentData(
                        id,
                        "file",
                        $"SYN-M9-FILE-{index + 1}",
                        $"synthetic-m9-evidence-{index + 1}.bin",
                        "application/octet-stream",
                        content.LongLength,
                        digest,
                        content,
                        1_800_000_000_300L + index),
                        CancellationToken);
                }

                var allocatedBeforeBackup = GC.GetTotalAllocatedBytes(precise: true);
                var backupInfo = await source.CreateEncryptedBackupAsync(backupPath, CancellationToken);
                var allocatedAfterBackup = GC.GetTotalAllocatedBytes(precise: true);

                backupAllocatedBytes = allocatedAfterBackup - allocatedBeforeBackup;
                backupSizeBytes = backupInfo.SizeBytes;
                backupSha256 = backupInfo.Sha256;
            }

            // Pre-existing destination: restore must take the File.Replace path
            // and preserve the previous bytes as office.db.pre-restore-*.db.
            using (var destination = new SqliteOfficeDatabase(destinationPath, Key))
                await destination.InitializeAsync(CancellationToken);

            var sourceSizeBytes = new FileInfo(sourcePath).Length;
            var destinationSizeBefore = new FileInfo(destinationPath).Length;
            var destinationHashBefore = await HashFileAsync(destinationPath);

            var allocatedBeforeRestore = GC.GetTotalAllocatedBytes(precise: true);
            var restoreInfo = await SqliteBackupRestoreService.RestoreEncryptedBackupAsync(
                backupPath, destinationPath, Key, CancellationToken);
            var allocatedAfterRestore = GC.GetTotalAllocatedBytes(precise: true);

            restoreAllocatedBytes = allocatedAfterRestore - allocatedBeforeRestore;

            Console.WriteLine(
                $"[M9] disk: source={sourceSizeBytes} B, backup={backupSizeBytes} B, " +
                $"destination-before={destinationSizeBefore} B, payload={TotalPayloadBytes} B");
            Console.WriteLine(
                $"[M9] memory: backup allocated={backupAllocatedBytes} B " +
                $"({backupAllocatedBytes * 100.0 / backupSizeBytes:F2}% of archive), " +
                $"restore allocated={restoreAllocatedBytes} B " +
                $"({restoreAllocatedBytes * 100.0 / backupSizeBytes:F2}% of archive)");

            // --- Disk footprint ---
            Assert.Equal(destinationPath, restoreInfo.DatabasePath);
            Assert.Equal(backupSizeBytes, new FileInfo(backupPath).Length);
            Assert.Equal(backupSizeBytes, restoreInfo.SizeBytes);
            Assert.Equal(backupSha256, await HashFileAsync(backupPath));
            Assert.InRange(
                backupSizeBytes,
                TotalPayloadBytes,
                sourceSizeBytes + 4L * 1024 * 1024);
            Assert.False(File.Exists(backupPath + "-wal"));
            Assert.False(File.Exists(backupPath + "-shm"));

            var preservedPath = Assert.Single(Directory.GetFiles(workspaceDir, "*.pre-restore-*"));
            Assert.Equal(preservedPath, restoreInfo.PreservedPreviousDatabasePath);
            Assert.Equal(destinationSizeBefore, new FileInfo(preservedPath).Length);
            Assert.Equal(destinationHashBefore, await HashFileAsync(preservedPath));
            using (SqlCipherRuntimeGuard.OpenExistingEncryptedDatabaseReadOnly(preservedPath, Key))
            {
                // The preserved previous database still authenticates after the swap.
            }

            Assert.Empty(Directory.GetFiles(mediaDir, ".*.partial*"));
            Assert.Empty(Directory.GetFiles(workspaceDir, ".*.restore-partial*"));

            // --- Memory footprint: strictly below the archive size, because a
            // whole-file in-memory copy would allocate at least that much ---
            Assert.True(
                backupAllocatedBytes < backupSizeBytes,
                $"Backup allocated {backupAllocatedBytes} B while producing a {backupSizeBytes} B archive; " +
                "a streaming backup must stay below the archive size.");
            Assert.True(
                restoreAllocatedBytes < backupSizeBytes,
                $"Restore allocated {restoreAllocatedBytes} B while replaying a {backupSizeBytes} B archive; " +
                "a streaming restore must stay below the archive size.");

            // --- Correctness gate for the measurements above ---
            using (var restored = new SqliteOfficeDatabase(destinationPath, Key))
            {
                await restored.InitializeAsync(CancellationToken);
                var repository = new SqliteAttachmentRepository(restored);
                foreach (var payload in payloads)
                {
                    var attachment = await repository.GetByIdAsync(payload.Id, CancellationToken);
                    Assert.NotNull(attachment);
                    Assert.Equal(payload.Digest, attachment.Sha256);
                    Assert.Equal(
                        payload.Digest,
                        Convert.ToHexStringLower(SHA256.HashData(attachment.Content)));
                    Assert.Equal(payload.Content, attachment.Content);
                }
            }
        }
        finally
        {
            foreach (var payload in payloads)
                Array.Clear(payload.Content);
            try
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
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

    private static async Task<string> HashFileAsync(string path)
    {
        var bytes = await File.ReadAllBytesAsync(path);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }
}
