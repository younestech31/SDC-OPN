using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using NotaryPro.Application.Exceptions;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class SqliteRepositoriesIntegrationTests
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;
    [Fact]
    public async Task Repositories_PersistFilesMovementsAndPartiesAcrossDatabaseReopen()
    {
        var path = NewDatabasePath();
        const string key = "Synthetic-Only-Integration-Key-2026";
        var openedOn = new DateOnly(2026, 12, 2);
        var now = DateTimeOffset.UtcNow;

        try
        {
            Guid fileId;
            Guid movementId;
            Guid partyId;

            using (var database = new SqliteOfficeDatabase(path, key))
            {
                await database.InitializeAsync(CancellationToken);

                var files = new SqliteOfficeFileRepository(database);
                var movements = new SqliteCashMovementRepository(database);
                var parties = new SqliteOfficePartyRepository(database);

                var file = OfficeFile.Create("SYN-INT-001", "Synthetic integration file", openedOn, now);
                await files.AddAsync(file, CancellationToken);
                fileId = file.Id;

                var movement = CashMovement.Create(
                    file.Id,
                    MovementKind.Receipt,
                    PaymentMethod.BankTransfer,
                    FundPool.ThirdParty,
                    Money.FromDinars(1250.75m),
                    openedOn,
                    "SYNTHETIC-RECEIPT",
                    "Synthetic test record only",
                    now);
                await movements.AddAsync(movement, CancellationToken);
                movementId = movement.Id;

                var party = OfficeParty.Create(
                    file.Id,
                    "Synthetic test party",
                    OfficePartyRole.Buyer,
                    now);
                await parties.AddAsync(party, CancellationToken);
                partyId = party.Id;

                var loadedFile = await files.GetByIdAsync(fileId, CancellationToken);
                Assert.NotNull(loadedFile);
                Assert.Equal(file.Reference, loadedFile.Reference);
                Assert.Equal(file.Status, loadedFile.Status);

                var loadedMovement = await movements.GetByIdAsync(movementId, CancellationToken);
                Assert.NotNull(loadedMovement);
                Assert.Equal(125075L, loadedMovement.Amount.Centimes);
                Assert.Equal(MovementSettlementStatus.Pending, loadedMovement.SettlementStatus);

                var loadedParty = Assert.Single(await parties.ListAsync(CancellationToken));
                Assert.Equal(partyId, loadedParty.Id);
            }

            using (var reopenedDatabase = new SqliteOfficeDatabase(path, key))
            {
                await reopenedDatabase.InitializeAsync(CancellationToken);

                var files = new SqliteOfficeFileRepository(reopenedDatabase);
                var movements = new SqliteCashMovementRepository(reopenedDatabase);
                var parties = new SqliteOfficePartyRepository(reopenedDatabase);

                var restoredFile = await files.GetByIdAsync(fileId, CancellationToken);
                var restoredMovement = await movements.GetByIdAsync(movementId, CancellationToken);
                var restoredParty = Assert.Single(await parties.ListAsync(CancellationToken));

                Assert.NotNull(restoredFile);
                Assert.Equal("SYN-INT-001", restoredFile.Reference);
                Assert.NotNull(restoredMovement);
                Assert.Equal(125075L, restoredMovement.Amount.Centimes);
                Assert.Equal(MovementSettlementStatus.Pending, restoredMovement.SettlementStatus);
                Assert.Equal(partyId, restoredParty.Id);

                restoredMovement.ConfirmSettlement("SYNTHETIC-PROOF-001", DateTimeOffset.UtcNow);
                await movements.UpdateAsync(restoredMovement, CancellationToken);

                var confirmed = await movements.GetByIdAsync(movementId, CancellationToken);
                Assert.NotNull(confirmed);
                Assert.Equal(MovementSettlementStatus.Confirmed, confirmed.SettlementStatus);
                Assert.Equal("SYNTHETIC-PROOF-001", confirmed.SettlementNote);
                Assert.NotNull(confirmed.SettledAtUtc);
            }

            using (var finalDatabase = new SqliteOfficeDatabase(path, key))
            {
                await finalDatabase.InitializeAsync(CancellationToken);
                var movements = new SqliteCashMovementRepository(finalDatabase);
                var finalMovement = await movements.GetByIdAsync(movementId, CancellationToken);

                Assert.NotNull(finalMovement);
                Assert.Equal(MovementSettlementStatus.Confirmed, finalMovement.SettlementStatus);
            }
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task OfficeFileRepository_RejectsDuplicateReferencesIgnoringCase()
    {
        var path = NewDatabasePath();
        const string key = "Synthetic-Only-Integration-Key-2026";

        try
        {
            using var database = new SqliteOfficeDatabase(path, key);
            await database.InitializeAsync(CancellationToken);

            var repository = new SqliteOfficeFileRepository(database);
            var date = new DateOnly(2026, 12, 2);
            var now = DateTimeOffset.UtcNow;

            await repository.AddAsync(OfficeFile.Create("SYN-DUP-001", "Synthetic A", date, now), CancellationToken);

            await Assert.ThrowsAsync<DuplicateOfficeFileReferenceException>(() =>
                repository.AddAsync(OfficeFile.Create("syn-dup-001", "Synthetic B", date, now), CancellationToken));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task CreateEncryptedBackup_CreatesIndependentVerifiedSnapshot()
    {
        var directory = Path.Combine(
            Path.GetTempPath(), "ComptaOPN-Backup-Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        var sourcePath = Path.Combine(directory, "office.db");
        var backupPath = Path.Combine(directory, "office-backup.db");
        const string key = "Synthetic-Only-Backup-Key-2026";
        var date = new DateOnly(2026, 12, 2);
        var now = DateTimeOffset.UtcNow;

        try
        {
            Guid fileId;
            using (var database = new SqliteOfficeDatabase(sourcePath, key))
            {
                await database.InitializeAsync(CancellationToken);

                var files = new SqliteOfficeFileRepository(database);
                var movements = new SqliteCashMovementRepository(database);
                var file = OfficeFile.Create("SYN-BACKUP-001", "Synthetic backup file", date, now);
                await files.AddAsync(file, CancellationToken);
                fileId = file.Id;

                var movement = CashMovement.Create(
                    file.Id,
                    MovementKind.Receipt,
                    PaymentMethod.Cash,
                    FundPool.Office,
                    Money.FromDinars(987.65m),
                    date,
                    "SYNTHETIC-BACKUP-RECEIPT",
                    "Synthetic backup test only",
                    now);
                await movements.AddAsync(movement, CancellationToken);

                var backup = await database.CreateEncryptedBackupAsync(backupPath, CancellationToken);

                Assert.Equal(backupPath, backup.FilePath);
                Assert.True(File.Exists(backupPath));
                Assert.Equal(new FileInfo(backupPath).Length, backup.SizeBytes);
                Assert.Equal(
                    Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(backupPath))),
                    backup.Sha256);
                Assert.False(HasPlaintextSqliteHeader(backupPath));
                Assert.False(File.Exists(backupPath + "-wal"));
                Assert.False(File.Exists(backupPath + "-shm"));

                await Assert.ThrowsAsync<IOException>(() =>
                    database.CreateEncryptedBackupAsync(backupPath, CancellationToken));
            }

            using (var restored = new SqliteOfficeDatabase(backupPath, key))
            {
                await restored.InitializeAsync(CancellationToken);

                var files = new SqliteOfficeFileRepository(restored);
                var movements = new SqliteCashMovementRepository(restored);

                var copiedFile = await files.GetByIdAsync(fileId, CancellationToken);
                Assert.NotNull(copiedFile);
                Assert.Equal("SYN-BACKUP-001", copiedFile.Reference);

                var copiedMovement = Assert.Single(await movements.ListRecentAsync(10, CancellationToken));
                Assert.Equal(98765L, copiedMovement.Amount.Centimes);
                Assert.Equal("SYNTHETIC-BACKUP-RECEIPT", copiedMovement.Reference);
            }

            Assert.Throws<SqliteException>(() =>
                SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(
                    backupPath, "Wrong-Synthetic-Backup-Key-2026"));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);

            var parent = Path.GetDirectoryName(directory);
            if (!string.IsNullOrWhiteSpace(parent)
                && Directory.Exists(parent)
                && !Directory.EnumerateFileSystemEntries(parent).Any())
                Directory.Delete(parent);
        }
    }

    [Fact]
    public async Task RestoreEncryptedBackup_PreservesPreviousDatabaseAndRestoresVerifiedSnapshot()
    {
        var directory = Path.Combine(
            Path.GetTempPath(), "ComptaOPN-Restore-Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        var sourcePath = Path.Combine(directory, "source-office.db");
        var backupPath = Path.Combine(directory, "office-backup.db");
        var destinationPath = Path.Combine(directory, "destination-office.db");
        const string key = "Synthetic-Only-Restore-Key-2026";
        var date = new DateOnly(2026, 12, 2);
        var now = DateTimeOffset.UtcNow;

        try
        {
            Guid sourceFileId;
            using (var source = new SqliteOfficeDatabase(sourcePath, key))
            {
                await source.InitializeAsync(CancellationToken);
                var files = new SqliteOfficeFileRepository(source);
                var movements = new SqliteCashMovementRepository(source);

                var sourceFile = OfficeFile.Create(
                    "SYN-RESTORE-SOURCE", "Synthetic source record", date, now);
                await files.AddAsync(sourceFile, CancellationToken);
                sourceFileId = sourceFile.Id;

                await movements.AddAsync(CashMovement.Create(
                    sourceFile.Id,
                    MovementKind.Receipt,
                    PaymentMethod.BankTransfer,
                    FundPool.ThirdParty,
                    Money.FromDinars(432.10m),
                    date,
                    "SYNTHETIC-RESTORE-RECEIPT",
                    "Synthetic restore test only",
                    now), CancellationToken);

                await source.CreateEncryptedBackupAsync(backupPath, CancellationToken);
            }

            Guid previousFileId;
            using (var destination = new SqliteOfficeDatabase(destinationPath, key))
            {
                await destination.InitializeAsync(CancellationToken);
                var files = new SqliteOfficeFileRepository(destination);
                var previousFile = OfficeFile.Create(
                    "SYN-RESTORE-OLD", "Synthetic previous record", date, now);
                await files.AddAsync(previousFile, CancellationToken);
                previousFileId = previousFile.Id;
            }

            var backupHashBefore = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(backupPath)));
            var previousDatabaseHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(destinationPath)));

            await Assert.ThrowsAsync<SqliteException>(() =>
                SqliteBackupRestoreService.RestoreEncryptedBackupAsync(
                    backupPath, destinationPath, "Wrong-Synthetic-Restore-Key-2026", CancellationToken));

            Assert.Equal(
                previousDatabaseHash,
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(destinationPath))));

            // A different key on the existing destination must never cause replacement.
            // An unrelated encrypted SQLite database is not a valid ComptaOPN backup.
            var invalidBackupPath = Path.Combine(directory, "unrelated-encrypted.db");
            using (SqlCipherRuntimeGuard.CreateNewEncryptedDatabase(invalidBackupPath, key))
            {
            }

            await Assert.ThrowsAsync<InvalidDataException>(() =>
                SqliteBackupRestoreService.RestoreEncryptedBackupAsync(
                    invalidBackupPath, destinationPath, key, CancellationToken));
            Assert.Equal(
                previousDatabaseHash,
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(destinationPath))));

            var differentKeyDestinationPath = Path.Combine(directory, "different-key-destination.db");
            using (var differentKeyDatabase = new SqliteOfficeDatabase(
                       differentKeyDestinationPath, "Different-Synthetic-Existing-Key-2026"))
            {
                await differentKeyDatabase.InitializeAsync(CancellationToken);
                var differentKeyFiles = new SqliteOfficeFileRepository(differentKeyDatabase);
                await differentKeyFiles.AddAsync(
                    OfficeFile.Create("SYN-RESTORE-DIFF-KEY", "Different key record", date, now),
                    CancellationToken);
            }

            var differentKeyHashBefore = Convert.ToHexString(
                SHA256.HashData(File.ReadAllBytes(differentKeyDestinationPath)));
            await Assert.ThrowsAsync<SqliteException>(() =>
                SqliteBackupRestoreService.RestoreEncryptedBackupAsync(
                    backupPath, differentKeyDestinationPath, key, CancellationToken));
            Assert.Equal(
                differentKeyHashBefore,
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(differentKeyDestinationPath))));

            // A stale WAL/SHM must be preserved and cause a fail-closed refusal.
            var staleWalPath = destinationPath + "-wal";
            await File.WriteAllTextAsync(staleWalPath, "synthetic stale WAL guard test", CancellationToken);
            await Assert.ThrowsAsync<IOException>(() =>
                SqliteBackupRestoreService.RestoreEncryptedBackupAsync(
                    backupPath, destinationPath, key, CancellationToken));
            Assert.True(File.Exists(staleWalPath));
            Assert.Equal(
                previousDatabaseHash,
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(destinationPath))));
            File.Delete(staleWalPath);

            var restore = await SqliteBackupRestoreService.RestoreEncryptedBackupAsync(
                backupPath, destinationPath, key, CancellationToken);

            Assert.Equal(destinationPath, restore.DatabasePath);
            Assert.NotNull(restore.PreservedPreviousDatabasePath);
            Assert.True(File.Exists(restore.PreservedPreviousDatabasePath));
            Assert.Equal(
                previousDatabaseHash,
                Convert.ToHexString(SHA256.HashData(
                    File.ReadAllBytes(restore.PreservedPreviousDatabasePath))));

            Assert.Equal(
                backupHashBefore,
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(backupPath))));

            using (var restored = new SqliteOfficeDatabase(destinationPath, key))
            {
                await restored.InitializeAsync(CancellationToken);
                var files = new SqliteOfficeFileRepository(restored);
                var movements = new SqliteCashMovementRepository(restored);

                var restoredFile = await files.GetByIdAsync(sourceFileId, CancellationToken);
                Assert.NotNull(restoredFile);
                Assert.Equal("SYN-RESTORE-SOURCE", restoredFile.Reference);
                Assert.Null(await files.GetByIdAsync(previousFileId, CancellationToken));

                var movement = Assert.Single(await movements.ListRecentAsync(10, CancellationToken));
                Assert.Equal(43210L, movement.Amount.Centimes);
                Assert.Equal("SYNTHETIC-RESTORE-RECEIPT", movement.Reference);
            }

            using (var previous = new SqliteOfficeDatabase(
                       restore.PreservedPreviousDatabasePath!, key))
            {
                await previous.InitializeAsync(CancellationToken);
                var files = new SqliteOfficeFileRepository(previous);
                var oldFile = await files.GetByIdAsync(previousFileId, CancellationToken);
                Assert.NotNull(oldFile);
                Assert.Equal("SYN-RESTORE-OLD", oldFile.Reference);
                Assert.Null(await files.GetByIdAsync(sourceFileId, CancellationToken));
            }

            var firstRunDestinationPath = Path.Combine(directory, "first-run-restored.db");
            var firstRunRestore = await SqliteBackupRestoreService.RestoreEncryptedBackupAsync(
                backupPath, firstRunDestinationPath, key, CancellationToken);
            Assert.Null(firstRunRestore.PreservedPreviousDatabasePath);
            Assert.True(File.Exists(firstRunDestinationPath));

            using (var firstRun = new SqliteOfficeDatabase(firstRunDestinationPath, key))
            {
                await firstRun.InitializeAsync(CancellationToken);
                var files = new SqliteOfficeFileRepository(firstRun);
                var restoredFirstRunFile = await files.GetByIdAsync(sourceFileId, CancellationToken);
                Assert.NotNull(restoredFirstRunFile);
                Assert.Equal("SYN-RESTORE-SOURCE", restoredFirstRunFile.Reference);
            }
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);

            var parent = Path.GetDirectoryName(directory);
            if (!string.IsNullOrWhiteSpace(parent)
                && Directory.Exists(parent)
                && !Directory.EnumerateFileSystemEntries(parent).Any())
                Directory.Delete(parent);
        }
    }

    private static bool HasPlaintextSqliteHeader(string path)
    {
        var expected = Encoding.ASCII.GetBytes("SQLite format 3\0");
        var actual = new byte[expected.Length];
        using var stream = File.OpenRead(path);
        var read = stream.Read(actual, 0, actual.Length);
        return read == actual.Length && actual.SequenceEqual(expected);
    }

    private static string NewDatabasePath() =>
        Path.Combine(Path.GetTempPath(), "ComptaOPN-Repository-Tests", Guid.NewGuid().ToString("N"), "office.db");

    private static void DeleteDatabaseFiles(string databasePath)
    {
        var directory = Path.GetDirectoryName(databasePath);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return;

        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var file = databasePath + suffix;
            if (File.Exists(file))
                File.Delete(file);
        }

        Directory.Delete(directory, recursive: false);
        var parent = Path.GetDirectoryName(directory);
        if (!string.IsNullOrWhiteSpace(parent)
            && Directory.Exists(parent)
            && !Directory.EnumerateFileSystemEntries(parent).Any())
            Directory.Delete(parent);
    }
}
