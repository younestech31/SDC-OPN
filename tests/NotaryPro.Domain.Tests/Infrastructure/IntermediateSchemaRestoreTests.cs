using Microsoft.Data.Sqlite;
using NotaryPro.Application.Abstractions;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

/// <summary>
/// Synthetic approximation of intermediate v17-v19 schemas, produced by removing
/// later objects from a current database. These fixtures are not original binaries
/// or databases produced by historical releases and do not replace their testing.
/// </summary>
public sealed class IntermediateSchemaRestoreTests
{
    private const string Key = "SYN-intermediate-restore-passphrase-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(19)]
    public async Task Restore_SyntheticIntermediateSchema_UpgradesBeforeSwapAndPreservesSeparateBalances(int version)
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-schema-restore-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var backup = Path.Combine(root, "backup.db");
        var target = Path.Combine(root, "office.db");
        try
        {
            await CreateSyntheticIntermediateDatabase(backup, version);
            using (var destination = new SqliteOfficeDatabase(target, Key))
            {
                await destination.InitializeAsync(Ct);
                await new SqliteOfficeProfileRepository(destination).UpsertAsync(
                    new OfficeProfileData("SYN-PREVIOUS", "SYN-NOTARY", "SYN-ADDRESS", "SYN-REGION", "SYN-TAX"),
                    1_800_000_000_000L, Ct);
            }
            PrepareStandaloneFile(target);
            var oldBytes = await File.ReadAllBytesAsync(target, Ct);
            var backupBytes = await File.ReadAllBytesAsync(backup, Ct);

            var result = await SqliteBackupRestoreService.RestoreEncryptedBackupAsync(backup, target, Key, Ct);
            Assert.NotNull(result.PreservedPreviousDatabasePath);
            Assert.Equal(oldBytes, await File.ReadAllBytesAsync(result.PreservedPreviousDatabasePath!, Ct));
            Assert.Equal(backupBytes, await File.ReadAllBytesAsync(backup, Ct));
            Assert.Empty(Directory.GetFiles(root, ".*.restore-partial*"));

            // Inspect before InitializeAsync: any migration must already have
            // happened on staging, before the live file was replaced.
            using (var restored = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabaseReadOnly(target, Key))
            {
                Assert.Equal(20, ScalarLong(restored, "PRAGMA user_version;"));
                Assert.Equal(19, ScalarLong(restored, "SELECT COUNT(*) FROM schema_migrations;"));
                Assert.Equal(1, ScalarLong(restored, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name = 'TR_attachments_immutable';"));
                Assert.Equal(1, ScalarLong(restored, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name = 'TR_audit_log_no_delete';"));
                if (version >= 18)
                    Assert.Equal(1, ScalarLong(restored, "SELECT COUNT(*) FROM office_profile WHERE office_name = 'SYN-LEGACY';"));
                if (version >= 19)
                    Assert.Equal(1, ScalarLong(restored, "SELECT COUNT(*) FROM document_templates WHERE code = 'client-statement' AND name = 'SYN-CUSTOM-TEMPLATE';"));
            }
            using (var restored = new SqliteOfficeDatabase(target, Key))
            {
                await restored.InitializeAsync(Ct);
                var opn = new SqliteOpnLedgerRepository(restored);
                var sdc = new SqliteSdcLedgerRepository(restored);
                Assert.Equal(10101, (await opn.GetPostedBalanceAsync(Ct)).Centimes);
                Assert.Equal(15152, (await sdc.GetPostedBalanceAsync(Ct)).Centimes);
            }
            using (var previous = new SqliteOfficeDatabase(result.PreservedPreviousDatabasePath!, Key))
            {
                await previous.InitializeAsync(Ct);
                Assert.Equal("SYN-PREVIOUS", (await new SqliteOfficeProfileRepository(previous).GetAsync(Ct))?.OfficeName);
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static async Task CreateSyntheticIntermediateDatabase(string path, int version)
    {
        using (var database = new SqliteOfficeDatabase(path, Key))
        {
            await database.InitializeAsync(Ct);
            await new SqliteOfficeProfileRepository(database).UpsertAsync(
                new OfficeProfileData("SYN-LEGACY", "SYN-NOTARY", "SYN-ADDRESS", "SYN-REGION", "SYN-TAX"),
                1_800_000_000_000L, Ct);
        }

        using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
        {
            using var insert = connection.CreateCommand();
            insert.CommandText = """
                INSERT INTO ledger_entries
                    (id, treasury_account_id, direction, amount_centimes, occurred_on, recorded_at_utc_unix_ms,
                     status, reference, evidence_reference, posted_at_utc_unix_ms)
                SELECT $opn, id, 'Receipt', 10101, '2026-01-01', 1800000000000,
                       'Posted', 'SYN-OPN', 'SYN-EVIDENCE-OPN', 1800000000001
                FROM treasury_accounts WHERE code = 'OPN';
                INSERT INTO ledger_entries
                    (id, treasury_account_id, direction, amount_centimes, occurred_on, recorded_at_utc_unix_ms,
                     status, reference, evidence_reference, posted_at_utc_unix_ms)
                SELECT $sdc, id, 'Receipt', 20202, '2026-01-01', 1800000000000,
                       'Posted', 'SYN-SDC', 'SYN-EVIDENCE-SDC', 1800000000001
                FROM treasury_accounts WHERE code = 'SDC';
                INSERT INTO ledger_entries
                    (id, treasury_account_id, direction, amount_centimes, occurred_on, recorded_at_utc_unix_ms,
                     status, reference, evidence_reference, posted_at_utc_unix_ms)
                SELECT $paid, id, 'Disbursement', 5050, '2026-01-02', 1800000000002,
                       'Posted', 'SYN-SDC-PAID', 'SYN-EVIDENCE-PAID', 1800000000003
                FROM treasury_accounts WHERE code = 'SDC';
                INSERT INTO ledger_entries
                    (id, treasury_account_id, direction, amount_centimes, occurred_on, recorded_at_utc_unix_ms, status, reference)
                SELECT $pending, id, 'Receipt', 999999, '2026-01-03', 1800000000004,
                       'PendingEvidence', 'SYN-PENDING'
                FROM treasury_accounts WHERE code = 'OPN';
                UPDATE document_templates SET name = 'SYN-CUSTOM-TEMPLATE' WHERE code = 'client-statement';
                """;
            insert.Parameters.AddWithValue("$opn", Guid.NewGuid());
            insert.Parameters.AddWithValue("$sdc", Guid.NewGuid());
            insert.Parameters.AddWithValue("$paid", Guid.NewGuid());
            insert.Parameters.AddWithValue("$pending", Guid.NewGuid());
            insert.ExecuteNonQuery();

            using var downgrade = connection.CreateCommand();
            downgrade.CommandText = "DROP TABLE attachments;";
            if (version < 19)
                downgrade.CommandText += " DROP TABLE notifications; DROP TABLE document_templates;";
            if (version < 18)
                downgrade.CommandText += " DROP TABLE office_profile; DROP TABLE audit_log; DROP TRIGGER TR_ledger_entries_no_delete; DROP TRIGGER TR_ledger_entries_immutable_core; ALTER TABLE ledger_entries DROP COLUMN payment_method;";
            downgrade.CommandText += $" DELETE FROM schema_migrations WHERE version > {version}; PRAGMA user_version = {version};";
            downgrade.ExecuteNonQuery();
            Assert.Equal(version, ScalarLong(connection, "PRAGMA user_version;"));
            Assert.Equal(version - 1, ScalarLong(connection, "SELECT COUNT(*) FROM schema_migrations;"));
            Assert.Equal(0, ScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'attachments';"));
            Assert.Equal(version < 19 ? 0 : 1, ScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'document_templates';"));
            Assert.Equal(version < 18 ? 0 : 1, ScalarLong(connection, "SELECT COUNT(*) FROM pragma_table_info('ledger_entries') WHERE name = 'payment_method';"));
        }
        PrepareStandaloneFile(path);
    }

    private static void PrepareStandaloneFile(string path)
    {
        using var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key);
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
        command.ExecuteNonQuery();
        command.CommandText = "PRAGMA journal_mode = DELETE;";
        Assert.Equal("delete", Convert.ToString(command.ExecuteScalar()), ignoreCase: true);
    }

    private static long ScalarLong(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }
}
