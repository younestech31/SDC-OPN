using NotaryPro.Infrastructure.Persistence;

// Compiled against the selected historical commit in a disposable CI directory.
// The passphrase and every inserted value are synthetic and public test data.
const string key = "SYN-historical-fixture-only-key-2026";
if (args.Length != 3 || !int.TryParse(args[2], out var expectedVersion))
    throw new ArgumentException("Expected source path, backup path, and schema version.");
if (SqliteOfficeDatabase.CurrentSchemaVersion != expectedVersion)
    throw new InvalidOperationException("Historical code does not match the expected schema version.");

using (var database = new SqliteOfficeDatabase(args[0], key))
{
    await database.InitializeAsync();
    using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(args[0], key))
    using (var command = connection.CreateCommand())
    {
        command.CommandText = """
            INSERT INTO ledger_entries
                (id, treasury_account_id, direction, amount_centimes, occurred_on, recorded_at_utc_unix_ms,
                 status, reference, evidence_reference, posted_at_utc_unix_ms)
            SELECT $opn, id, 'Receipt', 12001, '2026-01-01', 1800000000000,
                   'Posted', 'SYN-HIST-OPN', 'SYN-HIST-OPN-EVIDENCE', 1800000000001
            FROM treasury_accounts WHERE code = 'OPN';
            INSERT INTO ledger_entries
                (id, treasury_account_id, direction, amount_centimes, occurred_on, recorded_at_utc_unix_ms,
                 status, reference, evidence_reference, posted_at_utc_unix_ms)
            SELECT $sdc, id, 'Receipt', 23002, '2026-01-01', 1800000000000,
                   'Posted', 'SYN-HIST-SDC', 'SYN-HIST-SDC-EVIDENCE', 1800000000001
            FROM treasury_accounts WHERE code = 'SDC';
            INSERT INTO ledger_entries
                (id, treasury_account_id, direction, amount_centimes, occurred_on, recorded_at_utc_unix_ms, status, reference)
            SELECT $pending, id, 'Receipt', 999999, '2026-01-02', 1800000000002,
                   'PendingEvidence', 'SYN-HIST-PENDING'
            FROM treasury_accounts WHERE code = 'OPN';
            """;
        command.Parameters.AddWithValue("$opn", Guid.NewGuid());
        command.Parameters.AddWithValue("$sdc", Guid.NewGuid());
        command.Parameters.AddWithValue("$pending", Guid.NewGuid());
        command.ExecuteNonQuery();
        if (expectedVersion >= 19)
        {
            command.CommandText = "UPDATE document_templates SET name = 'SYN-HIST-CUSTOM' WHERE code = 'client-statement';";
            if (command.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("Historical template was not found.");
        }
    }
    await database.CreateEncryptedBackupAsync(args[1]);
}
using (var backup = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabaseReadOnly(args[1], key))
using (var command = backup.CreateCommand())
{
    command.CommandText = "PRAGMA user_version;";
    if (Convert.ToInt32(command.ExecuteScalar()) != expectedVersion)
        throw new InvalidOperationException("Backup has an unexpected schema version.");
}
if (File.Exists(args[1] + "-wal") || File.Exists(args[1] + "-shm"))
    throw new InvalidOperationException("Historical backup must be independent of sidecars.");
Console.WriteLine($"Created synthetic historical v{expectedVersion} backup.");
