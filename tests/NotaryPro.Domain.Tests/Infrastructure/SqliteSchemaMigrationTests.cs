using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Treasury;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class SqliteSchemaMigrationTests
{
    private const string Key = "Synthetic-Only-Schema-Migration-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FreshDatabase_UsesLatestSchema_AndReinitializationIsIdempotent()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            await database.InitializeAsync(CancellationToken);

            using var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key);
            Assert.Equal(21, ReadUserVersion(connection));
            Assert.Equal(1L, ExecuteScalarLong(
                connection,
                "SELECT COUNT(*) FROM schema_migrations WHERE version = 17 AND migration_id = '20261205_0016_cross_workflow_accounting_invariants';"));
            Assert.Equal(1L, ExecuteScalarLong(
                connection,
                "SELECT COUNT(*) FROM schema_migrations WHERE version = 18 AND migration_id = '20261205_0017_treasury_payment_method_office_profile_audit_log';"));
            Assert.Equal(1L, ExecuteScalarLong(
                connection,
                "SELECT COUNT(*) FROM pragma_table_info('ledger_entries') WHERE name = 'payment_method';"));
            Assert.Equal(1L, ExecuteScalarLong(
                connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'office_profile';"));
            Assert.Equal(1L, ExecuteScalarLong(
                connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'audit_log';"));
            Assert.Equal(1L, ExecuteScalarLong(
                connection,
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name = 'TR_audit_log_no_update';"));
            Assert.Equal(1L, ExecuteScalarLong(
                connection,
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name = 'TR_audit_log_no_delete';"));
            Assert.Equal(1L, ExecuteScalarLong(
                connection,
                "SELECT COUNT(*) FROM schema_migrations WHERE version = 19 AND migration_id = '20261205_0018_notifications_document_templates';"));
            Assert.Equal(1L, ExecuteScalarLong(
                connection,
                "SELECT COUNT(*) FROM schema_migrations WHERE version = 20 AND migration_id = '20261205_0019_attachments';"));
            Assert.Equal(1L, ExecuteScalarLong(
                connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'attachments';"));
            Assert.Equal(1L, ExecuteScalarLong(
                connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name = 'TR_attachments_immutable';"));
            Assert.Equal(1L, ExecuteScalarLong(
                connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = 'IX_attachments_linked';"));
            Assert.Equal(1L, ExecuteScalarLong(
                connection,
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'notifications';"));
            Assert.Equal(1L, ExecuteScalarLong(
                connection,
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'document_templates';"));
            Assert.Equal(1L, ExecuteScalarLong(
                connection,
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name = 'TR_notifications_identity_immutable';"));
            Assert.Equal(6L, ExecuteScalarLong(
                connection,
                "SELECT COUNT(*) FROM document_templates;"));
            Assert.Equal(1L, ExecuteScalarLong(
                connection,
                "SELECT COUNT(*) FROM schema_migrations WHERE version = 2 AND migration_id = '20261202_0001_schema_migration_history';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'schema_migrations';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'parties';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'sdc_client_ledger_entries';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'party_file_roles';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'sdc_client_ledger_contexts';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'sdc_allocation_holds';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'sdc_allocation_hold_releases';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'incoming_loan_cheques';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'incoming_loan_cheque_events';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'office_deposits';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM pragma_table_info('office_deposits') WHERE name = 'source_ledger_entry_id';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = 'UX_office_deposits_source_ledger_entry';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'tax_verifications';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'deposit_settlements';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'deposit_settlement_cheques';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'deposit_settlement_cheque_events';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'promoter_payment_batches';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'promoter_payment_batch_lines';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'promoter_payment_batch_line_events';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'promoter_payment_cheques';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'promoter_payment_cheque_events';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'promoter_payment_batch_deposit_net_lines';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'promoter_payment_batch_deposit_net_line_events';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'deposit_settlement_cheque_batch_events';"));
            Assert.True(ExecuteScalarLong(connection, """
                SELECT instr(sql, 'promoter_payment_batch_deposit_net_lines')
                FROM sqlite_master
                WHERE type = 'trigger' AND name = 'TR_promoter_payment_batches_approve_validated';
                """) > 0);
            Assert.True(ExecuteScalarLong(connection, """
                SELECT instr(sql, 'promoter_payment_batch_deposit_net_lines')
                FROM sqlite_master
                WHERE type = 'trigger' AND name = 'TR_promoter_payment_cheques_insert_approved_batch_only';
                """) > 0);
            Assert.Equal(1L, ExecuteScalarLong(connection, """
                SELECT COUNT(*) FROM sqlite_master
                WHERE type = 'trigger'
                    AND name = 'TR_sdc_client_ledger_entries_block_deposit_source_allocation_insert';
                """));
            Assert.Equal(1L, ExecuteScalarLong(connection, """
                SELECT COUNT(*) FROM sqlite_master
                WHERE type = 'trigger'
                    AND name = 'TR_sdc_client_ledger_entries_block_deposit_source_allocation_update';
                """));
            Assert.Equal(1L, ExecuteScalarLong(connection, """
                SELECT COUNT(*) FROM sqlite_master
                WHERE type = 'trigger'
                    AND name = 'TR_office_deposits_reject_preallocated_source_insert';
                """));
            Assert.Equal(1L, ExecuteScalarLong(connection, """
                SELECT COUNT(*) FROM sqlite_master
                WHERE type = 'trigger'
                    AND name = 'TR_office_deposits_reject_preallocated_source_update';
                """));
            Assert.Equal(1L, ExecuteScalarLong(connection, """
                SELECT COUNT(*) FROM sqlite_master
                WHERE type = 'index'
                    AND name = 'UX_deposit_settlement_cheque_events_account_number';
                """));
            Assert.Equal(1L, ExecuteScalarLong(connection, """
                SELECT COUNT(*) FROM sqlite_master
                WHERE type = 'trigger'
                    AND name = 'TR_sdc_allocation_holds_block_deposit_source_insert';
                """));
            Assert.Equal(1L, ExecuteScalarLong(connection, """
                SELECT COUNT(*) FROM sqlite_master
                WHERE type = 'trigger'
                    AND name = 'TR_office_deposits_reject_held_source_insert';
                """));
            Assert.Equal(1L, ExecuteScalarLong(connection, """
                SELECT COUNT(*) FROM sqlite_master
                WHERE type = 'trigger'
                    AND name = 'TR_deposit_settlement_cheque_events_disbursement_exclusive_insert';
                """));
            Assert.Equal(1L, ExecuteScalarLong(connection, """
                SELECT COUNT(*) FROM sqlite_master
                WHERE type = 'trigger'
                    AND name = 'TR_promoter_payment_cheque_events_disbursement_exclusive_insert';
                """));
            Assert.Equal(1L, ExecuteScalarLong(connection, """
                SELECT COUNT(*) FROM sqlite_master
                WHERE type = 'trigger'
                    AND name = 'TR_sdc_client_ledger_entries_disbursement_exclusive_insert';
                """));
            Assert.Equal(1L, ExecuteScalarLong(connection, """
                SELECT COUNT(*) FROM sqlite_master
                WHERE type = 'trigger'
                    AND name = 'TR_promoter_payment_cheques_cross_number_unique_insert';
                """));
            Assert.Equal(1L, ExecuteScalarLong(connection, """
                SELECT COUNT(*) FROM sqlite_master
                WHERE type = 'trigger'
                    AND name = 'TR_deposit_settlement_cheque_events_cross_number_unique_insert';
                """));
            Assert.Equal(1L, ExecuteScalarLong(connection, """
                SELECT COUNT(*) FROM sqlite_master
                WHERE type = 'trigger'
                    AND name = 'TR_promoter_payment_batches_cancelled_immutable';
                """));
            Assert.Equal(1L, ExecuteScalarLong(
                connection,
                "SELECT COUNT(*) FROM schema_migrations WHERE version = 21 AND migration_id = '20261206_0020_regulated_document_engine_v21';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'document_template_versions';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'issued_documents';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'document_events';"));
            Assert.Equal(6L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM document_template_versions WHERE status = 'Approved';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name = 'TR_issued_documents_no_delete';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name = 'TR_issued_documents_immutable_except_supersede';"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name = 'TR_document_events_no_update';"));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task ExistingVersionOneDatabase_UpgradesAndPreservesExistingRecords()
    {
        var path = NewDatabasePath();
        var fileId = Guid.NewGuid();
        try
        {
            await CreateVersionOneDatabaseAsync(path, fileId);

            using (var database = new SqliteOfficeDatabase(path, Key))
            {
                await database.InitializeAsync(CancellationToken);
                var repository = new SqliteOfficeFileRepository(database);
                var existing = await repository.GetByIdAsync(fileId, CancellationToken);

                Assert.NotNull(existing);
                Assert.Equal("SYN-V1-PRESERVE", existing.Reference);
                Assert.Equal("Synthetic v1 record", existing.Title);
                Assert.Equal(new DateOnly(2026, 11, 30), existing.OpenedOn);
            }

            using var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key);
            Assert.Equal(21, ReadUserVersion(connection));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM office_files;"));
            Assert.Equal(1L, ExecuteScalarLong(connection, "SELECT COUNT(*) FROM schema_migrations WHERE version = 2;"));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task FailedMigration_RollsBackSchema_AndRetryPreservesVersionOneData()
    {
        var path = NewDatabasePath();
        var fileId = Guid.NewGuid();
        try
        {
            await CreateVersionOneDatabaseAsync(path, fileId);
            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            {
                using var blocker = connection.CreateCommand();
                blocker.CommandText = """
                    CREATE TABLE migration_test_blocker (id INTEGER PRIMARY KEY);
                    CREATE INDEX IX_schema_migrations_applied_at_utc
                        ON migration_test_blocker(id);
                    """;
                blocker.ExecuteNonQuery();
            }

            using (var database = new SqliteOfficeDatabase(path, Key))
            {
                await Assert.ThrowsAsync<SqliteException>(() => database.InitializeAsync(CancellationToken));
            }

            using (var verification = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            {
                Assert.Equal(1, ReadUserVersion(verification));
                Assert.Equal(0L, ExecuteScalarLong(
                    verification,
                    "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'schema_migrations';"));
                Assert.Equal(1L, ExecuteScalarLong(verification, "SELECT COUNT(*) FROM office_files;"));
                using var unblock = verification.CreateCommand();
                unblock.CommandText = "DROP INDEX IX_schema_migrations_applied_at_utc; DROP TABLE migration_test_blocker;";
                unblock.ExecuteNonQuery();
            }

            using (var retry = new SqliteOfficeDatabase(path, Key))
            {
                await retry.InitializeAsync(CancellationToken);
                await retry.InitializeAsync(CancellationToken);
                var existing = await new SqliteOfficeFileRepository(retry).GetByIdAsync(fileId, CancellationToken);
                Assert.NotNull(existing);
                Assert.Equal("SYN-V1-PRESERVE", existing.Reference);
            }
            using var upgraded = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabaseReadOnly(path, Key);
            Assert.Equal(21, ReadUserVersion(upgraded));
            Assert.Equal(20L, ExecuteScalarLong(upgraded, "SELECT COUNT(*) FROM schema_migrations;"));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task RestoreAcceptsVersionOneBackup_UpgradesStagingAndPreservesData()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ComptaOPN-Schema-Restore-Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var legacyPath = Path.Combine(directory, "legacy-v1.db");
        var backupPath = Path.Combine(directory, "legacy-v1-backup.db");
        var restoredPath = Path.Combine(directory, "restored.db");
        var fileId = Guid.NewGuid();

        try
        {
            await CreateVersionOneDatabaseAsync(legacyPath, fileId);
            using (var source = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabaseReadOnly(legacyPath, Key))
            using (var destination = SqlCipherRuntimeGuard.CreateNewEncryptedDatabase(backupPath, Key))
            {
                using (var journal = destination.CreateCommand())
                {
                    journal.CommandText = "PRAGMA journal_mode = DELETE;";
                    _ = journal.ExecuteScalar();
                }
                source.BackupDatabase(destination);
            }

            var restore = await SqliteBackupRestoreService.RestoreEncryptedBackupAsync(
                backupPath, restoredPath, Key, CancellationToken);
            Assert.Null(restore.PreservedPreviousDatabasePath);

            using (var stagedResult = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabaseReadOnly(restoredPath, Key))
                Assert.Equal(21, ReadUserVersion(stagedResult));

            using (var database = new SqliteOfficeDatabase(restoredPath, Key))
            {
                await database.InitializeAsync(CancellationToken);
                var repository = new SqliteOfficeFileRepository(database);
                var restored = await repository.GetByIdAsync(fileId, CancellationToken);
                Assert.NotNull(restored);
                Assert.Equal("SYN-V1-PRESERVE", restored.Reference);
            }

            using var verification = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(restoredPath, Key);
            Assert.Equal(21, ReadUserVersion(verification));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Restore_WhenMigrationFails_PreservesDestinationAndCleansStaging()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SYN-restore-failed-migration", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var sourcePath = Path.Combine(directory, "legacy.db");
        var backupPath = Path.Combine(directory, "backup.db");
        var destinationPath = Path.Combine(directory, "destination.db");
        try
        {
            await CreateVersionOneDatabaseAsync(sourcePath, Guid.NewGuid());
            using (var source = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(sourcePath, Key))
            using (var command = source.CreateCommand())
            {
                // v2 tries to create the migration history table, which already exists.
                command.CommandText = "CREATE TABLE schema_migrations (unrelated TEXT);";
                command.ExecuteNonQuery();
            }
            using (var source = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabaseReadOnly(sourcePath, Key))
            using (var backup = SqlCipherRuntimeGuard.CreateNewEncryptedDatabase(backupPath, Key))
            {
                using var journal = backup.CreateCommand();
                journal.CommandText = "PRAGMA journal_mode = DELETE;";
                _ = journal.ExecuteScalar();
                source.BackupDatabase(backup);
            }
            using (var destination = new SqliteOfficeDatabase(destinationPath, Key))
                await destination.InitializeAsync(CancellationToken);
            var original = await File.ReadAllBytesAsync(destinationPath, CancellationToken);

            var error = await Assert.ThrowsAsync<SqliteException>(() => SqliteBackupRestoreService.RestoreEncryptedBackupAsync(
                backupPath, destinationPath, Key, CancellationToken));
            Assert.Contains("schema_migrations already exists", error.Message, StringComparison.OrdinalIgnoreCase);

            Assert.Equal(original, await File.ReadAllBytesAsync(destinationPath, CancellationToken));
            Assert.Empty(Directory.GetFiles(directory, "destination.db.pre-restore-*"));
            Assert.Empty(Directory.GetFiles(directory, ".*.restore-partial*"));
            using var verification = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabaseReadOnly(destinationPath, Key);
            Assert.Equal(21, ReadUserVersion(verification));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task UpgradedVersionOneDatabase_CanReadReconciliationLines()
    {
        var path = NewDatabasePath();
        try
        {
            await CreateVersionOneDatabaseAsync(path, Guid.NewGuid());
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var repository = new SqliteTreasuryReconciliationRepository(database);
            var account = await repository.GetAccountIdAsync(TreasuryAccountCode.OPN, CancellationToken);
            Assert.Empty(await repository.ListStatementLinesByAccountAsync(account, CancellationToken));
        }
        finally { DeleteDatabaseFiles(path); }
    }

    private static async Task CreateVersionOneDatabaseAsync(string path, Guid fileId)
    {
        using var connection = SqlCipherRuntimeGuard.CreateNewEncryptedDatabase(path, Key);
        var options = new DbContextOptionsBuilder<OfficeDbContext>()
            .UseSqlite(connection)
            .Options;

        await using (var context = new OfficeDbContext(options))
        {
            // Build the known v1 baseline from the EF model, then remove the
            // later account/ledger tables so this fixture is genuinely v1.
            await context.Database.EnsureCreatedAsync(CancellationToken);
            context.OfficeFiles.Add(new OfficeFileRecord
            {
                Id = fileId,
                Reference = "SYN-V1-PRESERVE",
                Title = "Synthetic v1 record",
                OpenedOn = new DateOnly(2026, 11, 30),
                Status = OfficeFileStatus.Open,
                CreatedAtUtcUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            });
            await context.SaveChangesAsync(CancellationToken);
        }

        using var version = connection.CreateCommand();
        version.CommandText = """
            DROP TABLE deposit_settlement_cheque_batch_events;
            DROP TABLE promoter_payment_batch_deposit_net_line_events;
            DROP TABLE promoter_payment_batch_deposit_net_lines;
            DROP TABLE promoter_payment_cheques;
            DROP TABLE promoter_payment_batch_line_events;
            DROP TABLE promoter_payment_batch_lines;
            DROP TABLE promoter_payment_batches;
            DROP TABLE deposit_settlement_cheque_events;
            DROP TABLE deposit_settlement_cheques;
            DROP TABLE deposit_settlements;
            DROP TABLE tax_verifications;
            DROP TABLE office_deposits;
            DROP TABLE incoming_loan_cheque_events;
            DROP TABLE incoming_loan_cheques;
            DROP TABLE sdc_allocation_hold_releases;
            DROP TABLE sdc_allocation_holds;
            DROP TABLE sdc_client_ledger_contexts;
            DROP TABLE party_file_roles;
            DROP TABLE sdc_client_ledger_entries;
            DROP TABLE parties;
            DROP TABLE treasury_statement_lines;
            DROP TABLE treasury_statements;
            DROP TABLE ledger_entries;
            DROP TABLE treasury_accounts;
            PRAGMA user_version = 1;
            """;
        version.ExecuteNonQuery();
    }

    private static int ReadUserVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static long ExecuteScalarLong(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string NewDatabasePath() =>
        Path.Combine(Path.GetTempPath(), "ComptaOPN-Schema-Migration-Tests", Guid.NewGuid().ToString("N"), "office.db");

    private static void DeleteDatabaseFiles(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return;

        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var file = path + suffix;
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
