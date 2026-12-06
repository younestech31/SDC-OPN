using System.Security.Cryptography;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

/// <summary>
/// SEC-05: backup/restore safety scenarios. Every rejected restore must leave
/// the existing destination database byte-identical and must not leak staging
/// files — a live database is never replaced before the restored copy is
/// validated (Agents.md §4).
/// </summary>
public sealed class BackupRestoreValidationTests
{
    private const string Key = "Synthetic-Only-Backup-Restore-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("TR_audit_log_no_update")]
    [InlineData("TR_audit_log_no_delete")]
    [InlineData("TR_ledger_entries_no_delete")]
    [InlineData("TR_ledger_entries_immutable_core")]
    [InlineData("TR_attachments_immutable")]
    public async Task Restore_RejectsMissingCriticalTrigger_AndPreservesExistingDestination(string triggerName)
    {
        var dir = NewDirectory();
        try
        {
            var sourcePath = Path.Combine(dir, "source.db");
            var backupPath = Path.Combine(dir, "backup.db");
            using (var source = new SqliteOfficeDatabase(sourcePath, Key))
            {
                await source.InitializeAsync(CancellationToken);
                using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(sourcePath, Key))
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = $"DROP TRIGGER \"{triggerName}\";";
                    command.ExecuteNonQuery();
                }
                // Backup API produces an independent, healthy encrypted file;
                // it must reach schema validation rather than fail on sidecars.
                await source.CreateEncryptedBackupAsync(backupPath, CancellationToken);
            }
            Assert.False(File.Exists(backupPath + "-wal"));
            Assert.False(File.Exists(backupPath + "-shm"));
            var sourceHash = await HashFileAsync(backupPath);
            var (destinationPath, destinationHash) = await CreateDestinationAsync(dir);

            var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
                SqliteBackupRestoreService.RestoreEncryptedBackupAsync(backupPath, destinationPath, Key, CancellationToken));
            Assert.Contains("trigger", error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(sourceHash, await HashFileAsync(backupPath));
            Assert.Equal(destinationHash, await HashFileAsync(destinationPath));
            AssertDestinationStillOpens(destinationPath);
            AssertNoStagingLeftovers(dir);
            Assert.Empty(Directory.GetFiles(dir, "*.pre-restore-*"));
        }
        finally { DeleteDirectory(dir); }
    }

    [Theory]
    [InlineData("TR_audit_log_no_update", "UPDATE", "audit_log")]
    [InlineData("TR_audit_log_no_delete", "DELETE", "audit_log")]
    [InlineData("TR_ledger_entries_no_delete", "DELETE", "ledger_entries")]
    [InlineData("TR_ledger_entries_immutable_core", "UPDATE", "ledger_entries")]
    [InlineData("TR_attachments_immutable", "UPDATE", "attachments")]
    public async Task Restore_RejectsNoOpProtectionTrigger_AndPreservesExistingDestination(
        string triggerName, string operation, string tableName)
    {
        var dir = NewDirectory();
        try
        {
            var sourcePath = Path.Combine(dir, "source.db");
            var backupPath = Path.Combine(dir, "backup.db");
            using (var source = new SqliteOfficeDatabase(sourcePath, Key))
            {
                await source.InitializeAsync(CancellationToken);
                using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(sourcePath, Key))
                using (var command = connection.CreateCommand())
                {
                    // All identifiers come from constant InlineData above.
                    command.CommandText = $"DROP TRIGGER \"{triggerName}\"; CREATE TRIGGER \"{triggerName}\" BEFORE {operation} ON \"{tableName}\" BEGIN SELECT 1; END;";
                    command.ExecuteNonQuery();
                }
                await source.CreateEncryptedBackupAsync(backupPath, CancellationToken);
            }
            Assert.False(File.Exists(backupPath + "-wal"));
            Assert.False(File.Exists(backupPath + "-shm"));
            var sourceHash = await HashFileAsync(backupPath);
            var (destinationPath, destinationHash) = await CreateDestinationAsync(dir);
            var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
                SqliteBackupRestoreService.RestoreEncryptedBackupAsync(backupPath, destinationPath, Key, CancellationToken));
            Assert.Contains("trigger", error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(sourceHash, await HashFileAsync(backupPath));
            Assert.Equal(destinationHash, await HashFileAsync(destinationPath));
            AssertDestinationStillOpens(destinationPath);
            AssertNoStagingLeftovers(dir);
            Assert.Empty(Directory.GetFiles(dir, "*.pre-restore-*"));
        }
        finally { DeleteDirectory(dir); }
    }

    [Fact]
    public async Task Restore_RejectsEquivalentButReformattedCriticalTrigger_FailsClosed()
    {
        var dir = NewDirectory();
        try
        {
            var sourcePath = Path.Combine(dir, "source.db");
            var backupPath = Path.Combine(dir, "backup.db");
            using (var source = new SqliteOfficeDatabase(sourcePath, Key))
            {
                await source.InitializeAsync(CancellationToken);
                using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(sourcePath, Key))
                using (var command = connection.CreateCommand())
                {
                    // Same audit protection and message, deliberately different formatting.
                    command.CommandText = """
                        DROP TRIGGER TR_audit_log_no_delete;
                        CREATE TRIGGER TR_audit_log_no_delete BEFORE DELETE ON audit_log BEGIN SELECT RAISE(ABORT, 'The operations audit log is append-only.'); END;
                        """;
                    command.ExecuteNonQuery();
                }
                await source.CreateEncryptedBackupAsync(backupPath, CancellationToken);
            }
            Assert.False(File.Exists(backupPath + "-wal"));
            Assert.False(File.Exists(backupPath + "-shm"));
            var (destinationPath, destinationHash) = await CreateDestinationAsync(dir);
            var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
                SqliteBackupRestoreService.RestoreEncryptedBackupAsync(backupPath, destinationPath, Key, CancellationToken));
            Assert.Contains("trigger", error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(destinationHash, await HashFileAsync(destinationPath));
            AssertDestinationStillOpens(destinationPath);
            AssertNoStagingLeftovers(dir);
            Assert.Empty(Directory.GetFiles(dir, "*.pre-restore-*"));
        }
        finally { DeleteDirectory(dir); }
    }

    [Fact]
    public async Task Restore_RejectsRequiredTriggerAttachedToAnotherTable()
    {
        var dir = NewDirectory();
        try
        {
            var sourcePath = Path.Combine(dir, "source.db");
            var backupPath = Path.Combine(dir, "backup.db");
            using (var source = new SqliteOfficeDatabase(sourcePath, Key))
            {
                await source.InitializeAsync(CancellationToken);
                using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(sourcePath, Key))
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = """
                        DROP TRIGGER TR_audit_log_no_delete;
                        CREATE TRIGGER TR_audit_log_no_delete BEFORE DELETE ON office_files
                        BEGIN SELECT 1; END;
                        """;
                    command.ExecuteNonQuery();
                }
                await source.CreateEncryptedBackupAsync(backupPath, CancellationToken);
            }
            Assert.False(File.Exists(backupPath + "-wal"));
            Assert.False(File.Exists(backupPath + "-shm"));
            var (destinationPath, destinationHash) = await CreateDestinationAsync(dir);
            var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
                SqliteBackupRestoreService.RestoreEncryptedBackupAsync(backupPath, destinationPath, Key, CancellationToken));
            Assert.Contains("trigger", error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(destinationHash, await HashFileAsync(destinationPath));
            AssertDestinationStillOpens(destinationPath);
            AssertNoStagingLeftovers(dir);
            Assert.Empty(Directory.GetFiles(dir, "*.pre-restore-*"));
        }
        finally { DeleteDirectory(dir); }
    }

    [Fact]
    public async Task Restore_WhenAlreadyCancelled_PreservesDestinationAndLeavesNoStaging()
    {
        var dir = NewDirectory();
        try
        {
            var sourcePath = Path.Combine(dir, "source.db");
            var backupPath = Path.Combine(dir, "backup.db");
            using (var database = new SqliteOfficeDatabase(sourcePath, Key))
            {
                await database.InitializeAsync(CancellationToken);
                await database.CreateEncryptedBackupAsync(backupPath, CancellationToken);
            }
            var (destinationPath, destinationHash) = await CreateDestinationAsync(dir);
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                SqliteBackupRestoreService.RestoreEncryptedBackupAsync(backupPath, destinationPath, Key, cancellation.Token));
            Assert.Equal(destinationHash, await HashFileAsync(destinationPath));
            AssertDestinationStillOpens(destinationPath);
            AssertNoStagingLeftovers(dir);
            Assert.Empty(Directory.GetFiles(dir, "*.pre-restore-*"));
        }
        finally { DeleteDirectory(dir); }
    }

    [Fact]
    public async Task CreateBackup_WhileDatabaseIsOpen_RestoresToWorkingDatabase()
    {
        var dir = NewDirectory();
        try
        {
            var sourcePath = Path.Combine(dir, "source.db");
            var backupPath = Path.Combine(dir, "backup.db");
            var restoredPath = Path.Combine(dir, "restored.db");

            using (var database = new SqliteOfficeDatabase(sourcePath, Key))
            {
                await database.InitializeAsync(CancellationToken);
                // Backup is taken while the live database is open and in use.
                await database.CreateEncryptedBackupAsync(backupPath, CancellationToken);
            }

            var info = await SqliteBackupRestoreService.RestoreEncryptedBackupAsync(
                backupPath, restoredPath, Key, CancellationToken);

            Assert.True(File.Exists(info.DatabasePath));
            Assert.Null(info.PreservedPreviousDatabasePath);

            using var restored = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(restoredPath, Key);
            Assert.Equal(
                SqliteOfficeDatabase.CurrentSchemaVersion.ToString(),
                Scalar(restored, "PRAGMA user_version;"));
            Assert.Equal(
                "3",
                Scalar(
                    restored,
                    "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('office_files', 'cash_movements', 'office_parties');"));
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task Restore_RejectsCorruptBackup_AndPreservesExistingDestination()
    {
        var dir = NewDirectory();
        try
        {
            var backupPath = Path.Combine(dir, "corrupt.db");
            await File.WriteAllBytesAsync(backupPath, new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02 }, CancellationToken);

            var (destinationPath, destinationHash) = await CreateDestinationAsync(dir);

            await Assert.ThrowsAnyAsync<Exception>(() =>
                SqliteBackupRestoreService.RestoreEncryptedBackupAsync(backupPath, destinationPath, Key, CancellationToken));

            Assert.Equal(destinationHash, await HashFileAsync(destinationPath));
            AssertDestinationStillOpens(destinationPath);
            AssertNoStagingLeftovers(dir);
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task Restore_RejectsTruncatedBackup_AndPreservesExistingDestination()
    {
        var dir = NewDirectory();
        try
        {
            var sourcePath = Path.Combine(dir, "source.db");
            var backupPath = Path.Combine(dir, "backup.db");
            using (var database = new SqliteOfficeDatabase(sourcePath, Key))
            {
                await database.InitializeAsync(CancellationToken);
                await database.CreateEncryptedBackupAsync(backupPath, CancellationToken);
            }

            var bytes = await File.ReadAllBytesAsync(backupPath, CancellationToken);
            await File.WriteAllBytesAsync(backupPath, bytes[..(bytes.Length / 2)], CancellationToken);

            var (destinationPath, destinationHash) = await CreateDestinationAsync(dir);

            await Assert.ThrowsAnyAsync<Exception>(() =>
                SqliteBackupRestoreService.RestoreEncryptedBackupAsync(backupPath, destinationPath, Key, CancellationToken));

            Assert.Equal(destinationHash, await HashFileAsync(destinationPath));
            AssertDestinationStillOpens(destinationPath);
            AssertNoStagingLeftovers(dir);
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task Restore_RejectsWrongPassphrase_AndPreservesExistingDestination()
    {
        var dir = NewDirectory();
        try
        {
            var sourcePath = Path.Combine(dir, "source.db");
            var backupPath = Path.Combine(dir, "backup.db");
            using (var database = new SqliteOfficeDatabase(sourcePath, Key))
            {
                await database.InitializeAsync(CancellationToken);
                await database.CreateEncryptedBackupAsync(backupPath, CancellationToken);
            }

            var (destinationPath, destinationHash) = await CreateDestinationAsync(dir);

            await Assert.ThrowsAnyAsync<Exception>(() =>
                SqliteBackupRestoreService.RestoreEncryptedBackupAsync(
                    backupPath, destinationPath, "Wrong-Passphrase-Not-The-Key", CancellationToken));

            Assert.Equal(destinationHash, await HashFileAsync(destinationPath));
            AssertDestinationStillOpens(destinationPath);
            AssertNoStagingLeftovers(dir);
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task Restore_RejectsEncryptedDatabaseWithoutApplicationTables()
    {
        var dir = NewDirectory();
        try
        {
            // A valid SQLCipher-4 file with an in-range user_version but none of
            // the application tables — must never replace a real database.
            var backupPath = Path.Combine(dir, "foreign.db");
            using (var connection = SqlCipherRuntimeGuard.CreateNewEncryptedDatabase(backupPath, Key))
            {
                using (var version = connection.CreateCommand())
                {
                    version.CommandText = "PRAGMA user_version = 5;";
                    version.ExecuteNonQuery();
                }

                using (var table = connection.CreateCommand())
                {
                    table.CommandText = "CREATE TABLE sample_data (id INTEGER PRIMARY KEY, value TEXT NOT NULL);";
                    table.ExecuteNonQuery();
                }
            }

            var (destinationPath, destinationHash) = await CreateDestinationAsync(dir);

            var ex = await Assert.ThrowsAsync<InvalidDataException>(() =>
                SqliteBackupRestoreService.RestoreEncryptedBackupAsync(backupPath, destinationPath, Key, CancellationToken));
            Assert.Contains("required ComptaOPN tables", ex.Message, StringComparison.Ordinal);

            Assert.Equal(destinationHash, await HashFileAsync(destinationPath));
            AssertDestinationStillOpens(destinationPath);
            AssertNoStagingLeftovers(dir);
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task Restore_RejectsUnsupportedSchemaVersion_AndPreservesExistingDestination()
    {
        var dir = NewDirectory();
        try
        {
            var sourcePath = Path.Combine(dir, "source.db");
            var backupPath = Path.Combine(dir, "backup.db");
            using (var database = new SqliteOfficeDatabase(sourcePath, Key))
            {
                await database.InitializeAsync(CancellationToken);
                await database.CreateEncryptedBackupAsync(backupPath, CancellationToken);
            }

            // Simulate a backup from a future/foreign schema.
            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(backupPath, Key))
            {
                using var version = connection.CreateCommand();
                version.CommandText = $"PRAGMA user_version = {SqliteOfficeDatabase.CurrentSchemaVersion + 80};";
                version.ExecuteNonQuery();
            }

            var (destinationPath, destinationHash) = await CreateDestinationAsync(dir);

            var ex = await Assert.ThrowsAsync<InvalidDataException>(() =>
                SqliteBackupRestoreService.RestoreEncryptedBackupAsync(backupPath, destinationPath, Key, CancellationToken));
            Assert.Contains("not supported", ex.Message, StringComparison.Ordinal);

            Assert.Equal(destinationHash, await HashFileAsync(destinationPath));
            AssertDestinationStillOpens(destinationPath);
            AssertNoStagingLeftovers(dir);
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task Restore_RejectsInvalidExistingDestination_WithoutReplacingIt()
    {
        var dir = NewDirectory();
        try
        {
            var sourcePath = Path.Combine(dir, "source.db");
            var backupPath = Path.Combine(dir, "backup.db");
            using (var database = new SqliteOfficeDatabase(sourcePath, Key))
            {
                await database.InitializeAsync(CancellationToken);
                await database.CreateEncryptedBackupAsync(backupPath, CancellationToken);
            }

            // Destination exists but is not a valid application database:
            // validation of the previous database must fail before any replace.
            var destinationPath = Path.Combine(dir, "destination.db");
            await File.WriteAllBytesAsync(destinationPath, new byte[] { 0x00, 0x11, 0x22, 0x33 }, CancellationToken);
            var destinationHash = await HashFileAsync(destinationPath);

            await Assert.ThrowsAnyAsync<Exception>(() =>
                SqliteBackupRestoreService.RestoreEncryptedBackupAsync(backupPath, destinationPath, Key, CancellationToken));

            Assert.Equal(destinationHash, await HashFileAsync(destinationPath));
            Assert.Empty(Directory.GetFiles(dir, "*.pre-restore-*.db"));
            AssertNoStagingLeftovers(dir);
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task Restore_RejectsWalSidecarNextToBackup()
    {
        var dir = NewDirectory();
        try
        {
            var sourcePath = Path.Combine(dir, "source.db");
            var backupPath = Path.Combine(dir, "backup.db");
            using (var database = new SqliteOfficeDatabase(sourcePath, Key))
            {
                await database.InitializeAsync(CancellationToken);
                await database.CreateEncryptedBackupAsync(backupPath, CancellationToken);
            }

            // Uncheckpointed WAL data must cause a refusal, not a guess.
            await File.WriteAllBytesAsync(backupPath + "-wal", new byte[] { 0x01 }, CancellationToken);

            var (destinationPath, destinationHash) = await CreateDestinationAsync(dir);

            var ex = await Assert.ThrowsAsync<IOException>(() =>
                SqliteBackupRestoreService.RestoreEncryptedBackupAsync(backupPath, destinationPath, Key, CancellationToken));
            Assert.Contains("WAL sidecar", ex.Message, StringComparison.Ordinal);

            Assert.Equal(destinationHash, await HashFileAsync(destinationPath));
            AssertNoStagingLeftovers(dir);
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task Restore_RejectsSourceEqualsDestination()
    {
        var dir = NewDirectory();
        try
        {
            var sourcePath = Path.Combine(dir, "source.db");
            using (var database = new SqliteOfficeDatabase(sourcePath, Key))
            {
                await database.InitializeAsync(CancellationToken);
            }

            await Assert.ThrowsAsync<ArgumentException>(() =>
                SqliteBackupRestoreService.RestoreEncryptedBackupAsync(sourcePath, sourcePath, Key, CancellationToken));
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task Restore_RejectsMissingBackupFile()
    {
        var dir = NewDirectory();
        try
        {
            var destinationPath = Path.Combine(dir, "destination.db");
            await Assert.ThrowsAsync<FileNotFoundException>(() =>
                SqliteBackupRestoreService.RestoreEncryptedBackupAsync(
                    Path.Combine(dir, "does-not-exist.db"), destinationPath, Key, CancellationToken));
            Assert.False(File.Exists(destinationPath));
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task BackupFile_ContainsNeitherPassphraseNorPlaintextDatabaseContent()
    {
        // SEC-08: the exported backup must be opaque — no passphrase bytes and
        // no readable table/row content (SQLCipher page-level encryption).
        var dir = NewDirectory();
        try
        {
            var sourcePath = Path.Combine(dir, "source.db");
            using (var database = new SqliteOfficeDatabase(sourcePath, Key))
            {
                await database.InitializeAsync(CancellationToken);
            }

            const string marker = "SYN-PLAINTEXT-MARKER-DO-NOT-LEAK-98765";
            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(sourcePath, Key))
            {
                using var create = connection.CreateCommand();
                create.CommandText = "CREATE TABLE syn_marker (value TEXT NOT NULL);";
                create.ExecuteNonQuery();
                using var insert = connection.CreateCommand();
                insert.CommandText = "INSERT INTO syn_marker (value) VALUES ($value);";
                insert.Parameters.AddWithValue("$value", marker);
                insert.ExecuteNonQuery();
            }

            using (var database = new SqliteOfficeDatabase(sourcePath, Key))
            {
                await database.InitializeAsync(CancellationToken); // idempotent — marker survives
                await database.CreateEncryptedBackupAsync(Path.Combine(dir, "backup.db"), CancellationToken);
            }

            var bytes = await File.ReadAllBytesAsync(Path.Combine(dir, "backup.db"), CancellationToken);

            Assert.False(StartsWithAscii(bytes, "SQLite format 3"), "backup must not be a plaintext SQLite file");
            Assert.False(ContainsAscii(bytes, Key), "passphrase must never appear in the backup");
            Assert.False(ContainsAscii(bytes, marker), "row content must never appear in the backup");
            Assert.False(ContainsAscii(bytes, "syn_marker"), "table names must never appear in the backup");
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    private static bool StartsWithAscii(byte[] haystack, string needle)
    {
        var ascii = System.Text.Encoding.ASCII.GetBytes(needle);
        if (haystack.Length < ascii.Length)
            return false;
        for (var i = 0; i < ascii.Length; i++)
        {
            if (haystack[i] != ascii[i])
                return false;
        }

        return true;
    }

    private static bool ContainsAscii(byte[] haystack, string needle)
    {
        var ascii = System.Text.Encoding.ASCII.GetBytes(needle);
        if (ascii.Length == 0 || haystack.Length < ascii.Length)
            return false;
        for (var i = 0; i <= haystack.Length - ascii.Length; i++)
        {
            if (haystack[i] != ascii[0])
                continue;
            var matched = true;
            for (var j = 1; j < ascii.Length; j++)
            {
                if (haystack[i + j] != ascii[j])
                {
                    matched = false;
                    break;
                }
            }

            if (matched)
                return true;
        }

        return false;
    }

    /// <summary>Creates a valid encrypted application database as a restore target.</summary>
    private static async Task<(string Path, string Hash)> CreateDestinationAsync(string dir)
    {
        var destinationPath = Path.Combine(dir, "destination.db");
        using (var database = new SqliteOfficeDatabase(destinationPath, Key))
        {
            await database.InitializeAsync(CancellationToken);
        }

        return (destinationPath, await HashFileAsync(destinationPath));
    }

    private static void AssertDestinationStillOpens(string destinationPath)
    {
        using var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(destinationPath, Key);
        Assert.Equal(
            SqliteOfficeDatabase.CurrentSchemaVersion.ToString(),
            Scalar(connection, "PRAGMA user_version;"));
    }

    private static void AssertNoStagingLeftovers(string dir)
    {
        Assert.Empty(Directory.GetFiles(dir, "*restore-partial*"));
        Assert.Empty(Directory.GetFiles(dir, "*.partial"));
    }

    private static string Scalar(Microsoft.Data.Sqlite.SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static async Task<string> HashFileAsync(string path)
    {
        var bytes = await File.ReadAllBytesAsync(path);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    private static string NewDirectory()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"sdcopn-backup-{Guid.NewGuid():N}");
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
