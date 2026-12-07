using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>
/// Restores a verified encrypted backup to a local database path. When a target
/// database already exists, it is atomically replaced while its previous bytes
/// are preserved at a unique pre-restore path.
/// </summary>
public static class SqliteBackupRestoreService
{
    public static async Task<EncryptedDatabaseRestoreInfo> RestoreEncryptedBackupAsync(
        string backupPath,
        string destinationPath,
        string passphrase,
        CancellationToken cancellationToken = default,
        string? destinationPassphrase = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(passphrase);

        var fullBackupPath = Path.GetFullPath(backupPath);
        var fullDestinationPath = Path.GetFullPath(destinationPath);

        if (string.Equals(fullBackupPath, fullDestinationPath, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The backup source and restore destination must be different files.");

        if (!File.Exists(fullBackupPath))
            throw new FileNotFoundException("The encrypted backup file does not exist.", fullBackupPath);

        EnsureNoSidecars(fullBackupPath, "backup source");

        var destinationDirectory = Path.GetDirectoryName(fullDestinationPath)
            ?? throw new ArgumentException("The restore destination must include a directory.", nameof(destinationPath));
        Directory.CreateDirectory(destinationDirectory);

        cancellationToken.ThrowIfCancellationRequested();
        var sourceHashBefore = await ComputeSha256Async(fullBackupPath, cancellationToken).ConfigureAwait(false);
        var temporaryPath = Path.Combine(
            destinationDirectory,
            $".{Path.GetFileName(fullDestinationPath)}.{Guid.NewGuid():N}.restore-partial");
        var temporaryFileExists = true;

        string? previousDatabasePath = null;
        try
        {
            await Task.Run(() =>
            {
                using var source = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabaseReadOnly(
                    fullBackupPath, passphrase);
                VerifyEncryptedDatabase(source);

                using var destination = SqlCipherRuntimeGuard.CreateNewEncryptedDatabase(
                    temporaryPath, passphrase);
                SetJournalMode(destination, "DELETE");
                source.BackupDatabase(destination);
                SetJournalMode(destination, "DELETE");
                VerifyEncryptedDatabase(destination);

                // Apply upgrades to the disposable staging copy, never to the
                // live destination. A failed migration leaves the live file intact.
                var version = Convert.ToInt32(
                    ExecuteScalarString(destination, "PRAGMA user_version;"),
                    System.Globalization.CultureInfo.InvariantCulture);
                SqliteSchemaMigrator.ApplyPending(destination, version, cancellationToken);
                VerifyMappedTablesAndColumns(destination);
                VerifyCriticalTriggerDefinitions(destination);
                VerifyEncryptedDatabase(destination);
            }, CancellationToken.None).ConfigureAwait(false);

            CleanupSidecars(temporaryPath);

            var temporaryInfo = new FileInfo(temporaryPath);
            if (!temporaryInfo.Exists || temporaryInfo.Length == 0)
                throw new InvalidDataException("The restored staging database is missing or empty.");

            var sourceHashAfter = await ComputeSha256Async(fullBackupPath, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(sourceHashBefore, sourceHashAfter, StringComparison.Ordinal))
                throw new InvalidDataException("The backup source changed during restore; the operation was aborted.");

            var stagingHash = await ComputeSha256Async(temporaryPath, cancellationToken).ConfigureAwait(false);
            if (File.Exists(fullDestinationPath))
            {
                EnsureNoSidecars(fullDestinationPath, "existing destination database");

                using (SqlCipherRuntimeGuard.OpenExistingEncryptedDatabaseReadOnly(
                           fullDestinationPath, destinationPassphrase ?? passphrase))
                {
                    // Authenticate and validate the previous database before replacing it.
                }

                EnsureDatabaseFileIsUnlocked(fullDestinationPath);
                previousDatabasePath = GetUniquePreviousPath(fullDestinationPath);

                cancellationToken.ThrowIfCancellationRequested();

                // Source and destination are deliberately in the same directory/volume.
                // File.Replace swaps the staged database and preserves the old file in one filesystem operation.
                File.Replace(
                    temporaryPath,
                    fullDestinationPath,
                    previousDatabasePath,
                    ignoreMetadataErrors: false);
                temporaryFileExists = false;
            }
            else
            {
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temporaryPath, fullDestinationPath);
                temporaryFileExists = false;
            }

            var restoredInfo = new FileInfo(fullDestinationPath);
            return new EncryptedDatabaseRestoreInfo(
                fullDestinationPath,
                previousDatabasePath,
                restoredInfo.Length,
                stagingHash,
                DateTimeOffset.UtcNow);
        }
        finally
        {
            if (temporaryFileExists)
            {
                CleanupSidecars(temporaryPath);
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
        }
    }

    private static void VerifyEncryptedDatabase(SqliteConnection connection)
    {
        var cipher = ExecuteScalarString(connection, "PRAGMA cipher;");
        if (!string.Equals(cipher, "sqlcipher", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The database is not using the required SQLCipher-compatible cipher.");

        var legacy = ExecuteScalarString(connection, "PRAGMA legacy;");
        if (!string.Equals(legacy, "4", StringComparison.Ordinal))
            throw new InvalidDataException("The database is not using SQLCipher compatibility level 4.");

        var schemaVersionText = ExecuteScalarString(connection, "PRAGMA user_version;");
        if (!int.TryParse(
                schemaVersionText,
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture,
                out var schemaVersion)
            || schemaVersion < 1
            || schemaVersion > SqliteOfficeDatabase.CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"The backup schema version '{schemaVersionText}' is not supported (supported: 1..{SqliteOfficeDatabase.CurrentSchemaVersion}).");
        }

        // Do not allow an unrelated encrypted SQLite file (including an empty
        // database with user_version=0) to replace an application database.
        var requiredTableCount = Convert.ToInt32(
            ExecuteScalarString(
                connection,
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('office_files', 'cash_movements', 'office_parties');"),
            System.Globalization.CultureInfo.InvariantCulture);

        if (requiredTableCount != 3)
            throw new InvalidDataException("The encrypted file does not contain the required ComptaOPN tables.");

        using (var foreignKeyCommand = connection.CreateCommand())
        {
            foreignKeyCommand.CommandText = "PRAGMA foreign_key_check;";
            using var foreignKeyReader = foreignKeyCommand.ExecuteReader();
            if (foreignKeyReader.Read())
                throw new InvalidDataException("The encrypted database contains a foreign-key integrity violation.");
        }

        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check;";
        using var reader = command.ExecuteReader();

        var rows = 0;
        while (reader.Read())
        {
            rows++;
            var result = reader.GetString(0);
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Database integrity check failed: {result}");
        }

        if (rows != 1)
            throw new InvalidDataException("The database returned an unexpected integrity-check result.");
    }

    /// <summary>
    /// Check the current EF model's mapped tables and columns on the upgraded
    /// staging file. This is not a full constraint, trigger or data audit.
    /// </summary>
    private static void VerifyMappedTablesAndColumns(SqliteConnection connection)
    {
        var options = new DbContextOptionsBuilder<OfficeDbContext>().UseSqlite(connection).Options;
        using var context = new OfficeDbContext(options);
        foreach (var table in context.Model.GetRelationalModel().Tables)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT name FROM pragma_table_info($name);";
            command.Parameters.AddWithValue("$name", table.Name);
            using var reader = command.ExecuteReader();
            var actual = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (reader.Read())
                actual.Add(reader.GetString(0));

            var missingColumns = table.Columns.Where(column => !actual.Contains(column.Name)).Select(column => column.Name).ToArray();
            if (actual.Count == 0 || missingColumns.Length > 0)
                throw new InvalidDataException($"The restored database is missing required application table or columns: {table.Name} ({string.Join(", ", missingColumns)}).");
        }
    }

    /// <summary>
    /// Compare selected triggers to their migration definitions as stored by the
    /// same SQLite runtime in memory. This is deliberately fail-closed, so even
    /// an equivalent reformat of these definitions can be rejected. It does not
    /// validate other triggers, constraints, other schema objects or all data.
    /// </summary>
    private static void VerifyCriticalTriggerDefinitions(SqliteConnection connection)
    {
        (string Name, string Table)[] required =
        [
            ("TR_audit_log_no_update", "audit_log"),
            ("TR_audit_log_no_delete", "audit_log"),
            ("TR_ledger_entries_no_delete", "ledger_entries"),
            ("TR_ledger_entries_immutable_core", "ledger_entries"),
            ("TR_attachments_immutable", "attachments"),
            ("TR_document_events_no_update", "document_events"),
            ("TR_document_events_no_delete", "document_events"),
            ("TR_issued_documents_no_delete", "issued_documents"),
            ("TR_issued_documents_immutable_except_supersede", "issued_documents"),
            ("TR_document_template_versions_approved_immutable", "document_template_versions"),
        ];

        // Ask SQLite itself to serialize the canonical migration definitions;
        // this avoids inventing a SQL parser and avoids touching the staged data.
        using var reference = new SqliteConnection("Data Source=:memory:;Pooling=False");
        reference.Open();
        using (var create = reference.CreateCommand())
        {
            create.CommandText = """
                CREATE TABLE audit_log (id TEXT, detail TEXT);
                CREATE TABLE ledger_entries (id TEXT, treasury_account_id TEXT, direction TEXT, amount_centimes INTEGER, occurred_on TEXT);
                CREATE TABLE attachments (id TEXT, linked_type TEXT, linked_id TEXT, sha256 TEXT, content BLOB);
                CREATE TABLE document_events (id TEXT, issued_document_id TEXT, template_version_id TEXT, event_type TEXT, detail TEXT, occurred_at_utc_unix_ms INTEGER);
                CREATE TABLE issued_documents (
                    id TEXT, document_number TEXT, document_type TEXT, template_id TEXT, template_version_id TEXT,
                    source_entity_type TEXT, source_entity_id TEXT, account_code TEXT, idempotency_key TEXT,
                    pdf_bytes BLOB, size_bytes INTEGER, sha256 TEXT, data_snapshot_json TEXT, status TEXT,
                    revises_document_id TEXT, revision_reason TEXT, issued_at_utc_unix_ms INTEGER
                );
                CREATE TABLE document_template_versions (
                    id TEXT, template_id TEXT, version_number INTEGER, status TEXT, document_type TEXT,
                    title TEXT, paper_size TEXT, orientation TEXT, components_json TEXT, notes TEXT,
                    created_at_utc_unix_ms INTEGER, approved_at_utc_unix_ms INTEGER
                );
                """;
            create.ExecuteNonQuery();
            foreach (var item in required)
            {
                create.CommandText = SqliteSchemaMigrator.GetRequiredTriggerSql(item.Name);
                create.ExecuteNonQuery();
            }
        }

        using var expected = reference.CreateCommand();
        using var actual = connection.CreateCommand();
        expected.CommandText = actual.CommandText =
            "SELECT sql FROM sqlite_master WHERE type = 'trigger' AND name = $name AND tbl_name = $table;";
        expected.Parameters.Add("$name", SqliteType.Text);
        expected.Parameters.Add("$table", SqliteType.Text);
        actual.Parameters.Add("$name", SqliteType.Text);
        actual.Parameters.Add("$table", SqliteType.Text);
        foreach (var item in required)
        {
            expected.Parameters["$name"].Value = actual.Parameters["$name"].Value = item.Name;
            expected.Parameters["$table"].Value = actual.Parameters["$table"].Value = item.Table;
            var expectedSql = expected.ExecuteScalar() as string;
            var actualSql = actual.ExecuteScalar() as string;
            if (expectedSql is null || actualSql is null ||
                !string.Equals(NormalizeSqlLineEndings(expectedSql), NormalizeSqlLineEndings(actualSql), StringComparison.Ordinal))
                throw new InvalidDataException("The restored database has a missing or unexpected protection trigger definition.");
        }
    }

    private static string NormalizeSqlLineEndings(string sql) =>
        sql.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();

    private static void SetJournalMode(SqliteConnection connection, string expectedMode)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA journal_mode = {expectedMode};";
        var actual = Convert.ToString(
            command.ExecuteScalar(),
            System.Globalization.CultureInfo.InvariantCulture);

        if (!string.Equals(actual, expectedMode, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"The restored database journal mode is '{actual}', not '{expectedMode}'.");
    }

    private static string ExecuteScalarString(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(
            command.ExecuteScalar(),
            System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static void EnsureNoSidecars(string databasePath, string description)
    {
        if (File.Exists(databasePath + "-wal") || File.Exists(databasePath + "-shm"))
        {
            throw new IOException(
                $"The {description} has WAL sidecar files. Restore is refused rather than guessing whether they contain uncheckpointed data.");
        }
    }

    private static void EnsureDatabaseFileIsUnlocked(string databasePath)
    {
        using var exclusive = new FileStream(
            databasePath,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None);
    }

    private static string GetUniquePreviousPath(string destinationPath)
    {
        var candidate = $"{destinationPath}.pre-restore-{DateTimeOffset.UtcNow:yyyyMMddHHmmssfff}.db";
        if (!File.Exists(candidate))
            return candidate;

        return $"{destinationPath}.pre-restore-{Guid.NewGuid():N}.db";
    }

    private static async Task<string> ComputeSha256Async(
        string path,
        CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }

    private static void CleanupSidecars(string databasePath)
    {
        foreach (var suffix in new[] { "-wal", "-shm" })
        {
            var sidecar = databasePath + suffix;
            if (File.Exists(sidecar))
                File.Delete(sidecar);
        }
    }
}

public sealed record EncryptedDatabaseRestoreInfo(
    string DatabasePath,
    string? PreservedPreviousDatabasePath,
    long SizeBytes,
    string Sha256,
    DateTimeOffset RestoredAtUtc);
