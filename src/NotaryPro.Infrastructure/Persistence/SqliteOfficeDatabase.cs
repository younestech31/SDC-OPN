using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Exceptions;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>
/// Serializes access to the single-user local database. The passphrase is held
/// only in process memory and is never written to settings or a connection file.
/// </summary>
public sealed class SqliteOfficeDatabase : IDisposable
{
    public const int CurrentSchemaVersion = 21;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _passphrase;
    private bool _initialized;
    private bool _disposed;

    // PERF-01: one authenticated SQLCipher connection serves a whole read/write
    // scope (for example one workspace snapshot with ~30 repository reads)
    // instead of being reopened and re-verified for every repository call. The
    // scope connection never outlives the scope, so no native file handle is
    // held while the application is idle.
    private SqliteConnection? _scopeConnection;
    private readonly AsyncLocal<int> _scopeDepth = new();
    private long _connectionsOpened;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _openCallSites = new();

    public SqliteOfficeDatabase(string databasePath, string passphrase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(passphrase);

        DatabasePath = Path.GetFullPath(databasePath);
        _passphrase = passphrase;
    }

    public string DatabasePath { get; }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_initialized)
                return;

            var passphrase = _passphrase
                ?? throw new ObjectDisposedException(nameof(SqliteOfficeDatabase));

            var directory = Path.GetDirectoryName(DatabasePath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            var wasNewDatabase = !File.Exists(DatabasePath);
            try
            {
                using var connection = wasNewDatabase
                    ? SqlCipherRuntimeGuard.CreateNewEncryptedDatabase(DatabasePath, passphrase)
                    : SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(DatabasePath, passphrase);

                var options = new DbContextOptionsBuilder<OfficeDbContext>()
                    .UseSqlite(connection)
                    .Options;

                await using var context = new OfficeDbContext(options);
                var schemaVersion = ReadSchemaVersion(connection);

                if (schemaVersion < 0 || schemaVersion > CurrentSchemaVersion)
                {
                    throw new InvalidOperationException(
                        $"The database schema version ({schemaVersion}) is not supported by this application (supported: 1..{CurrentSchemaVersion}).");
                }

                var effectiveSchemaVersion = schemaVersion;
                if (schemaVersion == 0)
                {
                    // Version 0 is reserved for a newly created database (or an
                    // interrupted first initialization). EnsureCreated is only
                    // used for this baseline; it is not a schema upgrade tool.
                    await context.Database.EnsureCreatedAsync(cancellationToken);
                    await context.Database.ExecuteSqlRawAsync(
                        "PRAGMA user_version = 1;",
                        cancellationToken);
                    effectiveSchemaVersion = 1;
                }

                SqliteSchemaMigrator.ApplyPending(connection, effectiveSchemaVersion, cancellationToken);
                _initialized = true;
            }
            catch
            {
                if (wasNewDatabase)
                    DeleteDatabaseAndSidecars(DatabasePath);
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    internal Task<T> WithContextAsync<T>(
        Func<OfficeDbContext, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return RunWithSharedConnectionAsync(operation, cancellationToken);
    }

    internal Task WithContextAsync(
        Func<OfficeDbContext, CancellationToken, Task> operation,
        CancellationToken cancellationToken) =>
        WithContextAsync(
            async (context, token) =>
            {
                await operation(context, token);
                return true;
            },
            cancellationToken);

    /// <summary>
    /// Runs <paramref name="operation"/> on one shared, already authenticated
    /// SQLCipher connection. Repository calls inside the scope reuse that
    /// connection instead of opening, decrypting and verifying a new one for
    /// every query (PERF-01).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The database gate is held for the whole outermost scope, so no other
    /// request can use the connection meanwhile and every read in the scope sees
    /// the same database state. Nested scopes in the same async flow reuse the
    /// outer scope instead of waiting on the gate.
    /// </para>
    /// <para>
    /// The connection is closed when the outermost scope ends. No native
    /// database handle survives idle time, so backup, restore, rekey and test or
    /// operator file operations never collide with a cached handle.
    /// </para>
    /// </remarks>
    public async Task WithSharedConnectionAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        var previousDepth = _scopeDepth.Value;
        if (previousDepth > 0)
        {
            _scopeDepth.Value = previousDepth + 1;
            try
            {
                await operation(cancellationToken);
            }
            finally
            {
                _scopeDepth.Value = previousDepth;
            }

            return;
        }

        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken);
        SqliteConnection? connection = null;
        try
        {
            if (!_initialized)
                throw new InvalidOperationException("The encrypted local database has not been initialized.");

            connection = OpenScopeConnectionUnsafe();
            _scopeDepth.Value = 1;
            try
            {
                await operation(cancellationToken);
            }
            finally
            {
                _scopeDepth.Value = 0;
            }
        }
        finally
        {
            connection?.Dispose();
            _gate.Release();
        }
    }

    /// <inheritdoc cref="WithSharedConnectionAsync(Func{CancellationToken, Task}, CancellationToken)"/>
    public async Task<T> WithSharedConnectionAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        T result = default!;
        await WithSharedConnectionAsync(
            async token => { result = await operation(token); },
            cancellationToken);
        return result;
    }

    private async Task<T> RunWithSharedConnectionAsync<T>(
        Func<OfficeDbContext, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        T result = default!;
        await WithSharedConnectionAsync(
            async token => { result = await ExecuteOperationAsync(operation, token); },
            cancellationToken);
        return result;
    }

    private async Task<T> ExecuteOperationAsync<T>(
        Func<OfficeDbContext, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        var connection = _scopeConnection
            ?? throw new InvalidOperationException("The shared database connection is not available.");

        await using var context = CreateContext(connection);
        T result;
        try
        {
            result = await operation(context, cancellationToken);
        }
        catch
        {
            // A failed operation must not leave a half-open transaction behind
            // on the shared connection, and cleanup must never mask the error.
            await TryDiscardAmbientTransactionAsync(context);
            throw;
        }

        await CompleteAmbientTransactionAsync(context);
        return result;
    }

    /// <summary>
    /// Opens the scope connection: authenticated against SQLCipher exactly as a
    /// standalone open would be, with the same cipher, legacy and header checks.
    /// </summary>
    private SqliteConnection OpenScopeConnectionUnsafe()
    {
        var passphrase = _passphrase
            ?? throw new ObjectDisposedException(nameof(SqliteOfficeDatabase));

        var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(DatabasePath, passphrase);
        _scopeConnection = connection;
        Interlocked.Increment(ref _connectionsOpened);
        var site = ResolveCallSite();
        _openCallSites.AddOrUpdate(site, 1, static (_, count) => count + 1);
        return connection;
    }

    /// <summary>
    /// Names the calling component for the diagnostics inventory. This is a
    /// stack walk over already loaded frames, used once per connection open.
    /// </summary>
    private static string ResolveCallSite()
    {
        var frames = new System.Diagnostics.StackTrace().GetFrames();
        for (var i = 1; i < frames.Length && i < 12; i++)
        {
            var declaring = frames[i].GetMethod()?.DeclaringType;
            if (declaring is null)
                continue;

            var name = declaring.FullName ?? declaring.Name;
            if (name.StartsWith("NotaryPro.", StringComparison.Ordinal)
                && !name.StartsWith("NotaryPro.Infrastructure.Persistence.SqliteOfficeDatabase", StringComparison.Ordinal))
            {
                return name;
            }
        }

        return "NotaryPro.Infrastructure.Persistence.SqliteOfficeDatabase";
    }

    /// <summary>
    /// Repositories that own their transaction dispose it before returning. One
    /// that returns while still inside it would leak the transaction onto the
    /// next operation sharing the connection, so it is rolled back and rejected.
    /// </summary>
    private static async Task CompleteAmbientTransactionAsync(OfficeDbContext context)
    {
        var ambient = context.Database.CurrentTransaction;
        if (ambient is null)
            return;

        await ambient.RollbackAsync(CancellationToken.None);
        await ambient.DisposeAsync();
        throw new InvalidOperationException(
            "A database operation must complete its own transaction before returning.");
    }

    private static async Task TryDiscardAmbientTransactionAsync(OfficeDbContext context)
    {
        var ambient = context.Database.CurrentTransaction;
        if (ambient is null)
            return;

        try
        {
            await ambient.RollbackAsync(CancellationToken.None);
        }
        catch
        {
            // Ignore: the original operation error is the one that matters.
        }

        try
        {
            await ambient.DisposeAsync();
        }
        catch
        {
            // Ignore: the original operation error is the one that matters.
        }
    }

    private static OfficeDbContext CreateContext(SqliteConnection connection)
    {
        var options = new DbContextOptionsBuilder<OfficeDbContext>()
            .UseSqlite(connection)
            .Options;

        return new OfficeDbContext(options);
    }

    private static int ReadSchemaVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static void DeleteDatabaseAndSidecars(string databasePath)
    {
        foreach (var path in new[] { databasePath, databasePath + "-wal", databasePath + "-shm" })
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    /// <summary>
    /// Creates a new encrypted snapshot using SQLite Online Backup API.
    /// The cancellation token controls waiting for the database gate; the native
    /// BackupDatabase operation itself is not interruptible.
    /// </summary>
    public async Task<EncryptedDatabaseBackupInfo> CreateEncryptedBackupAsync(
        string backupPath,
        CancellationToken cancellationToken = default,
        long? maximumSizeBytes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        if (maximumSizeBytes is <= 0)
            throw new ArgumentOutOfRangeException(nameof(maximumSizeBytes));
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fullBackupPath = Path.GetFullPath(backupPath);
        if (string.Equals(fullBackupPath, DatabasePath, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A backup must not overwrite the live database.", nameof(backupPath));

        var directory = Path.GetDirectoryName(fullBackupPath)
            ?? throw new ArgumentException("The backup path must include a directory.", nameof(backupPath));
        Directory.CreateDirectory(directory);

        await _gate.WaitAsync(cancellationToken);
        string? temporaryPath = null;
        try
        {
            if (!_initialized)
                throw new InvalidOperationException("The encrypted local database has not been initialized.");
            if (File.Exists(fullBackupPath))
                throw new IOException("Refusing to overwrite an existing backup.");

            var passphrase = _passphrase
                ?? throw new ObjectDisposedException(nameof(SqliteOfficeDatabase));

            temporaryPath = Path.Combine(
                directory,
                $".{Path.GetFileName(fullBackupPath)}.{Guid.NewGuid():N}.partial");

            cancellationToken.ThrowIfCancellationRequested();

            await Task.Run(() =>
            {
                using var source = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(
                    DatabasePath, passphrase);
                using var destination = SqlCipherRuntimeGuard.CreateNewEncryptedDatabase(
                    temporaryPath, passphrase);

                SetJournalMode(destination, "DELETE");
                source.BackupDatabase(destination);

                // Keep the archived snapshot independent of WAL sidecars.
                SetJournalMode(destination, "DELETE");
                VerifyBackupConnection(destination);
            }, CancellationToken.None).ConfigureAwait(false);

            CleanupSidecars(temporaryPath);

            var fileInfo = new FileInfo(temporaryPath);
            if (!fileInfo.Exists || fileInfo.Length == 0)
                throw new InvalidDataException("The encrypted backup file is missing or empty.");

            // Do not publish an API backup that the matching restore transport
            // cannot accept. The temporary snapshot is cleaned in finally; no
            // existing backup or live database is overwritten.
            if (maximumSizeBytes is long maximum && fileInfo.Length > maximum)
            {
                throw new BackupExportSizeLimitExceededException(fileInfo.Length, maximum);
            }

            string sha256;
            await using (var stream = File.OpenRead(temporaryPath))
            {
                var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
                sha256 = Convert.ToHexString(hash);
            }

            // Same-directory rename prevents readers from observing a partial backup.
            File.Move(temporaryPath, fullBackupPath);
            temporaryPath = null;

            var finalInfo = new FileInfo(fullBackupPath);
            return new EncryptedDatabaseBackupInfo(
                fullBackupPath,
                finalInfo.Length,
                sha256,
                DateTimeOffset.UtcNow);
        }
        finally
        {
            if (temporaryPath is not null)
            {
                CleanupSidecars(temporaryPath);
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }

            _gate.Release();
        }
    }

    private static void SetJournalMode(SqliteConnection connection, string expectedMode)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA journal_mode = {expectedMode};";
        var actual = Convert.ToString(
            command.ExecuteScalar(),
            System.Globalization.CultureInfo.InvariantCulture);

        if (!string.Equals(actual, expectedMode, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"The backup database journal mode is '{actual}', not '{expectedMode}'.");
    }

    private static void VerifyBackupConnection(SqliteConnection connection)
    {
        using (var cipherCommand = connection.CreateCommand())
        {
            cipherCommand.CommandText = "PRAGMA cipher;";
            var cipher = Convert.ToString(
                cipherCommand.ExecuteScalar(),
                System.Globalization.CultureInfo.InvariantCulture);

            if (!string.Equals(cipher, "sqlcipher", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The backup destination is not using the required SQLCipher-compatible cipher.");
        }

        using (var legacyCommand = connection.CreateCommand())
        {
            legacyCommand.CommandText = "PRAGMA legacy;";
            var legacy = Convert.ToString(
                legacyCommand.ExecuteScalar(),
                System.Globalization.CultureInfo.InvariantCulture);

            if (!string.Equals(legacy, "4", StringComparison.Ordinal))
                throw new InvalidDataException("The backup destination is not using SQLCipher compatibility level 4.");
        }

        using var integrityCommand = connection.CreateCommand();
        integrityCommand.CommandText = "PRAGMA integrity_check;";
        using var reader = integrityCommand.ExecuteReader();

        var rows = 0;
        while (reader.Read())
        {
            rows++;
            var result = reader.GetString(0);
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"The encrypted backup failed SQLite integrity_check: {result}");
        }

        if (rows != 1)
            throw new InvalidDataException("The encrypted backup returned an unexpected integrity_check result.");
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

    /// <summary>
    /// Number of encrypted connections opened for query work since this
    /// instance was created. Performance regression tests use it to prove a
    /// snapshot performs one open, not one per repository call.
    /// </summary>
    public long OpenedQueryConnectionCount => Interlocked.Read(ref _connectionsOpened);

    /// <summary>
    /// Diagnostic inventory of how many query connections each calling component
    /// opened. Exposed so a performance regression names its source instead of
    /// only raising a count.
    /// </summary>
    public IReadOnlyDictionary<string, int> OpenedQueryConnectionSites => _openCallSites;

    public void Dispose()
    {
        if (_disposed)
            return;

        _scopeConnection = null;
        _passphrase = null;
        _disposed = true;
    }
}

/// <summary>
/// Applies small, ordered SQLite schema upgrades. Each migration and its
/// user_version update commit atomically so a failed upgrade can be retried.
/// </summary>
internal static class SqliteSchemaMigrator
{
    private sealed record Migration(int Version, string Id, string[] Commands);

    private static readonly Migration[] Migrations =
    [
        new(
            2,
            "20261202_0001_schema_migration_history",
            [
                """
                CREATE TABLE schema_migrations (
                    version INTEGER NOT NULL PRIMARY KEY CHECK (version > 0),
                    migration_id TEXT NOT NULL UNIQUE,
                    applied_at_utc_unix_ms INTEGER NOT NULL CHECK (applied_at_utc_unix_ms > 0)
                );
                """,
                """
                CREATE INDEX IX_schema_migrations_applied_at_utc
                    ON schema_migrations(applied_at_utc_unix_ms);
                """
            ]),
        new(
            3,
            "20261202_0002_opn_sdc_ledger",
            [
                """
                CREATE TABLE IF NOT EXISTS treasury_accounts (
                    id TEXT NOT NULL PRIMARY KEY,
                    code TEXT NOT NULL COLLATE NOCASE,
                    display_name TEXT NOT NULL,
                    is_active INTEGER NOT NULL CHECK (is_active IN (0, 1)),
                    CONSTRAINT CK_treasury_accounts_code CHECK (code IN ('OPN', 'SDC'))
                );
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_treasury_accounts_code
                    ON treasury_accounts(code);
                """,
                """
                INSERT OR IGNORE INTO treasury_accounts (id, code, display_name, is_active)
                VALUES
                    ('10000000-0000-4000-8000-000000000001', 'OPN', 'حساب المكتب (OPN)', 1),
                    ('10000000-0000-4000-8000-000000000002', 'SDC', 'حساب الزبائن (SDC)', 1);
                """,
                """
                CREATE TABLE IF NOT EXISTS ledger_entries (
                    id TEXT NOT NULL PRIMARY KEY,
                    treasury_account_id TEXT NOT NULL,
                    direction TEXT NOT NULL CHECK (direction IN ('Receipt', 'Disbursement')),
                    amount_centimes INTEGER NOT NULL CHECK (amount_centimes > 0),
                    occurred_on TEXT NOT NULL,
                    recorded_at_utc_unix_ms INTEGER NOT NULL,
                    status TEXT NOT NULL CHECK (status IN ('PendingEvidence', 'Posted')),
                    reference TEXT NULL,
                    evidence_reference TEXT NULL,
                    notes TEXT NULL,
                    posted_at_utc_unix_ms INTEGER NULL,
                    CONSTRAINT CK_ledger_entries_evidence CHECK (
                        (status = 'PendingEvidence' AND evidence_reference IS NULL AND posted_at_utc_unix_ms IS NULL)
                        OR
                        (status = 'Posted' AND length(trim(evidence_reference)) > 0 AND posted_at_utc_unix_ms IS NOT NULL)
                    ),
                    FOREIGN KEY (treasury_account_id) REFERENCES treasury_accounts(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_ledger_entries_account_date
                    ON ledger_entries(treasury_account_id, occurred_on);
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_ledger_entries_account_status
                    ON ledger_entries(treasury_account_id, status);
                """
            ]),
        new(
            4,
            "20261202_0003_treasury_reconciliation",
            [
                """
                CREATE UNIQUE INDEX IF NOT EXISTS AK_ledger_entries_id_treasury_account_id
                    ON ledger_entries(id, treasury_account_id);
                """,
                """
                CREATE TABLE IF NOT EXISTS treasury_statements (
                    id TEXT NOT NULL PRIMARY KEY,
                    treasury_account_id TEXT NOT NULL,
                    reference TEXT NOT NULL,
                    period_start TEXT NOT NULL,
                    period_end TEXT NOT NULL,
                    opening_balance_centimes INTEGER NOT NULL,
                    closing_balance_centimes INTEGER NOT NULL,
                    recorded_at_utc_unix_ms INTEGER NOT NULL,
                    CONSTRAINT CK_treasury_statements_period CHECK (period_end >= period_start),
                    FOREIGN KEY (treasury_account_id) REFERENCES treasury_accounts(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS AK_treasury_statements_id_treasury_account_id
                    ON treasury_statements(id, treasury_account_id);
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_treasury_statements_account_period
                    ON treasury_statements(treasury_account_id, period_start, period_end);
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_treasury_statements_account_reference
                    ON treasury_statements(treasury_account_id, reference);
                """,
                """
                CREATE TABLE IF NOT EXISTS treasury_statement_lines (
                    id TEXT NOT NULL PRIMARY KEY,
                    statement_id TEXT NOT NULL,
                    treasury_account_id TEXT NOT NULL,
                    direction TEXT NOT NULL CHECK (direction IN ('Receipt', 'Disbursement')),
                    amount_centimes INTEGER NOT NULL CHECK (amount_centimes > 0),
                    occurred_on TEXT NOT NULL,
                    reference TEXT NULL,
                    description TEXT NULL,
                    matched_ledger_entry_id TEXT NULL,
                    FOREIGN KEY (statement_id, treasury_account_id)
                        REFERENCES treasury_statements(id, treasury_account_id) ON DELETE RESTRICT,
                    FOREIGN KEY (matched_ledger_entry_id, treasury_account_id)
                        REFERENCES ledger_entries(id, treasury_account_id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_treasury_statement_lines_matched_entry
                    ON treasury_statement_lines(matched_ledger_entry_id)
                    WHERE matched_ledger_entry_id IS NOT NULL;
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_treasury_statement_lines_statement_date
                    ON treasury_statement_lines(statement_id, occurred_on);
                """
            ]),
        new(
            5,
            "20261202_0004_sdc_client_subledger",
            [
                """
                CREATE TABLE IF NOT EXISTS parties (
                    id TEXT NOT NULL PRIMARY KEY,
                    display_name TEXT NOT NULL COLLATE NOCASE,
                    party_type TEXT NOT NULL CHECK (party_type IN ('Individual', 'Organization')),
                    notes TEXT NULL,
                    created_at_utc_unix_ms INTEGER NOT NULL CHECK (created_at_utc_unix_ms > 0),
                    CONSTRAINT CK_parties_display_name CHECK (length(trim(display_name)) > 0)
                );
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_parties_display_name
                    ON parties(display_name);
                """,
                """
                CREATE TABLE IF NOT EXISTS sdc_client_ledger_entries (
                    id TEXT NOT NULL PRIMARY KEY,
                    party_id TEXT NOT NULL,
                    treasury_account_id TEXT NOT NULL,
                    source_ledger_entry_id TEXT NOT NULL,
                    entry_type TEXT NOT NULL CHECK (entry_type IN ('Allocation', 'Payment', 'Correction')),
                    direction TEXT NOT NULL CHECK (direction IN ('Receipt', 'Disbursement')),
                    amount_centimes INTEGER NOT NULL CHECK (amount_centimes > 0),
                    occurred_on TEXT NOT NULL,
                    recorded_at_utc_unix_ms INTEGER NOT NULL CHECK (recorded_at_utc_unix_ms > 0),
                    reference TEXT NULL,
                    notes TEXT NULL,
                    reverses_entry_id TEXT NULL,
                    CONSTRAINT CK_sdc_client_ledger_entries_shape CHECK (
                        (entry_type = 'Allocation' AND direction = 'Receipt' AND reverses_entry_id IS NULL)
                        OR
                        (entry_type = 'Payment' AND direction = 'Disbursement' AND reverses_entry_id IS NULL)
                        OR
                        (entry_type = 'Correction' AND reverses_entry_id IS NOT NULL AND length(trim(notes)) > 0)
                    ),
                    FOREIGN KEY (party_id) REFERENCES parties(id) ON DELETE RESTRICT,
                    FOREIGN KEY (treasury_account_id) REFERENCES treasury_accounts(id) ON DELETE RESTRICT,
                    FOREIGN KEY (source_ledger_entry_id, treasury_account_id)
                        REFERENCES ledger_entries(id, treasury_account_id) ON DELETE RESTRICT,
                    FOREIGN KEY (reverses_entry_id)
                        REFERENCES sdc_client_ledger_entries(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_sdc_client_ledger_entries_party_date
                    ON sdc_client_ledger_entries(party_id, occurred_on, recorded_at_utc_unix_ms);
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_sdc_client_ledger_entries_source
                    ON sdc_client_ledger_entries(source_ledger_entry_id);
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_sdc_client_ledger_entries_reverses
                    ON sdc_client_ledger_entries(reverses_entry_id);
                """
            ]),
        new(
            6,
            "20261202_0005_party_file_roles_and_financial_context",
            [
                """
                CREATE TABLE IF NOT EXISTS party_file_roles (
                    id TEXT NOT NULL PRIMARY KEY,
                    party_id TEXT NOT NULL,
                    office_file_id TEXT NOT NULL,
                    role TEXT NOT NULL CHECK (role IN ('Client', 'Depositor', 'RightsHolder', 'Beneficiary', 'Promoter', 'Bank', 'TaxCollector', 'Other')),
                    created_at_utc_unix_ms INTEGER NOT NULL CHECK (created_at_utc_unix_ms > 0),
                    FOREIGN KEY (party_id) REFERENCES parties(id) ON DELETE RESTRICT,
                    FOREIGN KEY (office_file_id) REFERENCES office_files(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_party_file_roles_party_file_role
                    ON party_file_roles(party_id, office_file_id, role);
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_party_file_roles_file
                    ON party_file_roles(office_file_id);
                """,
                """
                CREATE TABLE IF NOT EXISTS sdc_client_ledger_contexts (
                    ledger_entry_id TEXT NOT NULL PRIMARY KEY,
                    office_file_id TEXT NULL,
                    promoter_party_id TEXT NULL,
                    rights_holder_party_id TEXT NULL,
                    project_reference TEXT NULL CHECK (project_reference IS NULL OR length(trim(project_reference)) > 0),
                    property_unit_reference TEXT NULL CHECK (property_unit_reference IS NULL OR length(trim(property_unit_reference)) > 0),
                    FOREIGN KEY (ledger_entry_id) REFERENCES sdc_client_ledger_entries(id) ON DELETE RESTRICT,
                    FOREIGN KEY (office_file_id) REFERENCES office_files(id) ON DELETE RESTRICT,
                    FOREIGN KEY (promoter_party_id) REFERENCES parties(id) ON DELETE RESTRICT,
                    FOREIGN KEY (rights_holder_party_id) REFERENCES parties(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_sdc_client_ledger_contexts_file
                    ON sdc_client_ledger_contexts(office_file_id);
                """
            ]),
        new(
            7,
            "20261202_0006_sdc_allocation_holds",
            [
                """
                CREATE TABLE IF NOT EXISTS sdc_allocation_holds (
                    id TEXT NOT NULL PRIMARY KEY,
                    treasury_account_id TEXT NOT NULL,
                    source_ledger_entry_id TEXT NOT NULL,
                    amount_centimes INTEGER NOT NULL CHECK (amount_centimes > 0),
                    reason TEXT NOT NULL CHECK (length(trim(reason)) > 0),
                    created_at_utc_unix_ms INTEGER NOT NULL CHECK (created_at_utc_unix_ms > 0),
                    FOREIGN KEY (treasury_account_id) REFERENCES treasury_accounts(id) ON DELETE RESTRICT,
                    FOREIGN KEY (source_ledger_entry_id, treasury_account_id)
                        REFERENCES ledger_entries(id, treasury_account_id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_sdc_allocation_holds_source
                    ON sdc_allocation_holds(source_ledger_entry_id);
                """,
                """
                CREATE TABLE IF NOT EXISTS sdc_allocation_hold_releases (
                    id TEXT NOT NULL PRIMARY KEY,
                    hold_id TEXT NOT NULL,
                    amount_centimes INTEGER NOT NULL CHECK (amount_centimes > 0),
                    reason TEXT NOT NULL CHECK (length(trim(reason)) > 0),
                    released_at_utc_unix_ms INTEGER NOT NULL CHECK (released_at_utc_unix_ms > 0),
                    FOREIGN KEY (hold_id) REFERENCES sdc_allocation_holds(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_sdc_allocation_hold_releases_hold
                    ON sdc_allocation_hold_releases(hold_id, released_at_utc_unix_ms);
                """
            ]),
        new(
            8,
            "20261202_0007_incoming_loan_cheques",
            [
                """
                CREATE TABLE IF NOT EXISTS incoming_loan_cheques (
                    id TEXT NOT NULL PRIMARY KEY,
                    bank_party_id TEXT NOT NULL,
                    cheque_number TEXT NOT NULL COLLATE NOCASE CHECK (length(trim(cheque_number)) > 0),
                    cheque_date TEXT NOT NULL,
                    approved_loan_amount_centimes INTEGER NOT NULL CHECK (approved_loan_amount_centimes > 0),
                    released_loan_amount_centimes INTEGER NOT NULL CHECK (released_loan_amount_centimes > 0),
                    cheque_amount_centimes INTEGER NOT NULL CHECK (cheque_amount_centimes > 0),
                    borrower_party_id TEXT NOT NULL,
                    office_file_id TEXT NOT NULL,
                    promoter_party_id TEXT NULL,
                    loan_reference TEXT NOT NULL CHECK (length(trim(loan_reference)) > 0),
                    project_reference TEXT NULL,
                    property_unit_reference TEXT NULL,
                    received_at_utc_unix_ms INTEGER NOT NULL CHECK (received_at_utc_unix_ms > 0),
                    CONSTRAINT CK_incoming_loan_cheques_amounts CHECK (
                        released_loan_amount_centimes <= approved_loan_amount_centimes
                        AND cheque_amount_centimes <= released_loan_amount_centimes
                    ),
                    FOREIGN KEY (bank_party_id) REFERENCES parties(id) ON DELETE RESTRICT,
                    FOREIGN KEY (borrower_party_id) REFERENCES parties(id) ON DELETE RESTRICT,
                    FOREIGN KEY (office_file_id) REFERENCES office_files(id) ON DELETE RESTRICT,
                    FOREIGN KEY (promoter_party_id) REFERENCES parties(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_incoming_loan_cheques_bank_number
                    ON incoming_loan_cheques(bank_party_id, cheque_number);
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_incoming_loan_cheques_office_file
                    ON incoming_loan_cheques(office_file_id);
                """,
                """
                CREATE TABLE IF NOT EXISTS incoming_loan_cheque_events (
                    id TEXT NOT NULL PRIMARY KEY,
                    cheque_id TEXT NOT NULL,
                    sequence INTEGER NOT NULL CHECK (sequence > 0),
                    event_type TEXT NOT NULL CHECK (event_type IN ('Received', 'Deposited', 'PendingCollection', 'Collected', 'Returned', 'Rejected', 'Cancelled')),
                    occurred_at_utc_unix_ms INTEGER NOT NULL CHECK (occurred_at_utc_unix_ms > 0),
                    recorded_at_utc_unix_ms INTEGER NOT NULL CHECK (recorded_at_utc_unix_ms > 0),
                    reference TEXT NULL,
                    notes TEXT NULL,
                    sdc_ledger_entry_id TEXT NULL,
                    treasury_account_id TEXT NULL,
                    CONSTRAINT CK_incoming_loan_cheque_events_shape CHECK (
                        (event_type = 'Collected' AND sdc_ledger_entry_id IS NOT NULL AND treasury_account_id IS NOT NULL)
                        OR
                        (event_type <> 'Collected' AND sdc_ledger_entry_id IS NULL AND treasury_account_id IS NULL)
                    ),
                    FOREIGN KEY (cheque_id) REFERENCES incoming_loan_cheques(id) ON DELETE RESTRICT,
                    FOREIGN KEY (sdc_ledger_entry_id, treasury_account_id)
                        REFERENCES ledger_entries(id, treasury_account_id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_incoming_loan_cheque_events_sequence
                    ON incoming_loan_cheque_events(cheque_id, sequence);
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_incoming_loan_cheque_events_sdc_entry
                    ON incoming_loan_cheque_events(sdc_ledger_entry_id);
                """
            ]),
        new(
            9,
            "20261202_0008_office_deposits",
            [
                """
                CREATE TABLE IF NOT EXISTS office_deposits (
                    id TEXT NOT NULL PRIMARY KEY,
                    treasury_account_id TEXT NOT NULL,
                    office_file_id TEXT NOT NULL,
                    depositor_party_id TEXT NOT NULL,
                    rights_holder_party_id TEXT NOT NULL,
                    beneficiary_party_id TEXT NULL,
                    original_amount_centimes INTEGER NOT NULL CHECK (original_amount_centimes > 0),
                    occurred_on TEXT NOT NULL,
                    reference TEXT NOT NULL COLLATE NOCASE CHECK (length(trim(reference)) > 0),
                    notes TEXT NULL,
                    created_at_utc_unix_ms INTEGER NOT NULL CHECK (created_at_utc_unix_ms > 0),
                    status TEXT NOT NULL CHECK (status IN ('PendingTaxVerification', 'TaxVerified', 'Settled', 'Cancelled')),
                    FOREIGN KEY (treasury_account_id) REFERENCES treasury_accounts(id) ON DELETE RESTRICT,
                    FOREIGN KEY (office_file_id) REFERENCES office_files(id) ON DELETE RESTRICT,
                    FOREIGN KEY (depositor_party_id) REFERENCES parties(id) ON DELETE RESTRICT,
                    FOREIGN KEY (rights_holder_party_id) REFERENCES parties(id) ON DELETE RESTRICT,
                    FOREIGN KEY (beneficiary_party_id) REFERENCES parties(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_office_deposits_account_reference
                    ON office_deposits(treasury_account_id, reference);
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_office_deposits_office_file
                    ON office_deposits(office_file_id);
                """
            ]),
        new(
            10,
            "20261202_0009_tax_verifications",
            [
                """
                CREATE TABLE IF NOT EXISTS tax_verifications (
                    id TEXT NOT NULL PRIMARY KEY,
                    deposit_id TEXT NOT NULL,
                    document_reference TEXT NOT NULL CHECK (length(trim(document_reference)) > 0),
                    document_date TEXT NOT NULL,
                    tax_office_party_id TEXT NOT NULL,
                    documented_debt_amount_centimes INTEGER NOT NULL CHECK (documented_debt_amount_centimes >= 0),
                    notes TEXT NULL,
                    verified_at_utc_unix_ms INTEGER NOT NULL CHECK (verified_at_utc_unix_ms > 0),
                    FOREIGN KEY (deposit_id) REFERENCES office_deposits(id) ON DELETE RESTRICT,
                    FOREIGN KEY (tax_office_party_id) REFERENCES parties(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_tax_verifications_deposit
                    ON tax_verifications(deposit_id);
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_tax_verifications_tax_office
                    ON tax_verifications(tax_office_party_id);
                """
            ]),
        new(
            11,
            "20261202_0010_deposit_settlement_cheques",
            [
                """
                CREATE TABLE IF NOT EXISTS deposit_settlements (
                    id TEXT NOT NULL PRIMARY KEY,
                    deposit_id TEXT NOT NULL,
                    tax_verification_id TEXT NOT NULL,
                    original_amount_centimes INTEGER NOT NULL CHECK (original_amount_centimes > 0),
                    tax_amount_centimes INTEGER NOT NULL CHECK (tax_amount_centimes >= 0),
                    net_amount_centimes INTEGER NOT NULL CHECK (net_amount_centimes >= 0),
                    created_at_utc_unix_ms INTEGER NOT NULL CHECK (created_at_utc_unix_ms > 0),
                    CONSTRAINT CK_deposit_settlements_amounts CHECK (
                        original_amount_centimes = tax_amount_centimes + net_amount_centimes
                    ),
                    FOREIGN KEY (deposit_id) REFERENCES office_deposits(id) ON DELETE RESTRICT,
                    FOREIGN KEY (tax_verification_id) REFERENCES tax_verifications(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_deposit_settlements_deposit
                    ON deposit_settlements(deposit_id);
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_deposit_settlements_tax_verification
                    ON deposit_settlements(tax_verification_id);
                """,
                """
                CREATE TABLE IF NOT EXISTS deposit_settlement_cheques (
                    id TEXT NOT NULL PRIMARY KEY,
                    settlement_id TEXT NOT NULL,
                    treasury_account_id TEXT NOT NULL,
                    payee_party_id TEXT NOT NULL,
                    cheque_type TEXT NOT NULL CHECK (cheque_type IN ('Tax', 'Net')),
                    amount_centimes INTEGER NOT NULL CHECK (amount_centimes > 0),
                    created_at_utc_unix_ms INTEGER NOT NULL CHECK (created_at_utc_unix_ms > 0),
                    FOREIGN KEY (settlement_id) REFERENCES deposit_settlements(id) ON DELETE RESTRICT,
                    FOREIGN KEY (treasury_account_id) REFERENCES treasury_accounts(id) ON DELETE RESTRICT,
                    FOREIGN KEY (payee_party_id) REFERENCES parties(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS AK_deposit_settlement_cheques_id_account
                    ON deposit_settlement_cheques(id, treasury_account_id);
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_deposit_settlement_cheques_settlement_type
                    ON deposit_settlement_cheques(settlement_id, cheque_type);
                """,
                """
                CREATE TABLE IF NOT EXISTS deposit_settlement_cheque_events (
                    id TEXT NOT NULL PRIMARY KEY,
                    cheque_id TEXT NOT NULL,
                    treasury_account_id TEXT NOT NULL,
                    sequence INTEGER NOT NULL CHECK (sequence > 0),
                    event_type TEXT NOT NULL CHECK (event_type IN ('Issued', 'Delivered', 'Cleared', 'Returned', 'Rejected', 'Cancelled')),
                    occurred_at_utc_unix_ms INTEGER NOT NULL CHECK (occurred_at_utc_unix_ms > 0),
                    recorded_at_utc_unix_ms INTEGER NOT NULL CHECK (recorded_at_utc_unix_ms > 0),
                    cheque_number TEXT NULL,
                    cheque_date TEXT NULL,
                    evidence_reference TEXT NULL,
                    notes TEXT NULL,
                    treasury_ledger_entry_id TEXT NULL,
                    CONSTRAINT CK_deposit_settlement_cheque_events_clear_shape CHECK (
                        (event_type = 'Cleared' AND treasury_ledger_entry_id IS NOT NULL AND length(trim(evidence_reference)) > 0)
                        OR
                        (event_type <> 'Cleared' AND treasury_ledger_entry_id IS NULL)
                    ),
                    FOREIGN KEY (cheque_id, treasury_account_id)
                        REFERENCES deposit_settlement_cheques(id, treasury_account_id) ON DELETE RESTRICT,
                    FOREIGN KEY (treasury_ledger_entry_id, treasury_account_id)
                        REFERENCES ledger_entries(id, treasury_account_id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_deposit_settlement_cheque_events_sequence
                    ON deposit_settlement_cheque_events(cheque_id, sequence);
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_deposit_settlement_cheque_events_ledger_entry
                    ON deposit_settlement_cheque_events(treasury_ledger_entry_id)
                    WHERE treasury_ledger_entry_id IS NOT NULL;
                """
            ]),
        new(
            12,
            "20261205_0011_promoter_payment_batches",
            [
                """
                CREATE TABLE IF NOT EXISTS promoter_payment_batches (
                    id TEXT NOT NULL PRIMARY KEY,
                    promoter_party_id TEXT NOT NULL,
                    treasury_account_id TEXT NOT NULL,
                    period_start TEXT NOT NULL,
                    period_end TEXT NOT NULL,
                    status TEXT NOT NULL CHECK (status IN ('Draft', 'Approved', 'Cancelled')),
                    total_amount_centimes INTEGER NOT NULL CHECK (total_amount_centimes >= 0),
                    created_at_utc_unix_ms INTEGER NOT NULL CHECK (created_at_utc_unix_ms > 0),
                    approved_at_utc_unix_ms INTEGER NULL,
                    CONSTRAINT CK_promoter_payment_batches_period CHECK (period_end >= period_start),
                    CONSTRAINT CK_promoter_payment_batches_approval CHECK (
                        (status = 'Approved' AND total_amount_centimes > 0 AND approved_at_utc_unix_ms IS NOT NULL)
                        OR
                        (status <> 'Approved' AND approved_at_utc_unix_ms IS NULL)
                    ),
                    FOREIGN KEY (promoter_party_id) REFERENCES parties(id) ON DELETE RESTRICT,
                    FOREIGN KEY (treasury_account_id) REFERENCES treasury_accounts(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_promoter_payment_batches_promoter_period
                    ON promoter_payment_batches(promoter_party_id, period_start, period_end, created_at_utc_unix_ms);
                """,
                """
                CREATE TABLE IF NOT EXISTS promoter_payment_batch_lines (
                    id TEXT NOT NULL PRIMARY KEY,
                    batch_id TEXT NOT NULL,
                    allocation_entry_id TEXT NOT NULL,
                    source_ledger_entry_id TEXT NOT NULL,
                    treasury_account_id TEXT NOT NULL,
                    client_party_id TEXT NOT NULL,
                    office_file_id TEXT NOT NULL,
                    source_type TEXT NOT NULL CHECK (source_type IN ('BankLoanAllocation', 'ClientReceiptAllocation')),
                    client_name TEXT NOT NULL,
                    office_file_reference TEXT NOT NULL,
                    project_reference TEXT NULL,
                    property_unit_reference TEXT NULL,
                    source_date TEXT NOT NULL,
                    allocation_date TEXT NOT NULL,
                    source_reference TEXT NOT NULL,
                    funding_reference TEXT NULL,
                    funding_party_name TEXT NULL,
                    source_amount_centimes INTEGER NOT NULL CHECK (source_amount_centimes > 0),
                    original_allocated_amount_centimes INTEGER NOT NULL CHECK (original_allocated_amount_centimes > 0),
                    corrected_amount_centimes INTEGER NOT NULL CHECK (corrected_amount_centimes >= 0),
                    reserved_before_draft_centimes INTEGER NOT NULL CHECK (reserved_before_draft_centimes >= 0),
                    available_at_draft_centimes INTEGER NOT NULL CHECK (available_at_draft_centimes > 0),
                    proposed_amount_centimes INTEGER NOT NULL CHECK (
                        proposed_amount_centimes > 0 AND proposed_amount_centimes <= available_at_draft_centimes
                    ),
                    corrected_at_approval_centimes INTEGER NULL CHECK (corrected_at_approval_centimes >= 0),
                    reserved_at_approval_centimes INTEGER NULL CHECK (reserved_at_approval_centimes >= 0),
                    available_at_approval_centimes INTEGER NULL CHECK (available_at_approval_centimes >= 0),
                    decision TEXT NOT NULL CHECK (decision IN ('Included', 'Excluded', 'Deferred')),
                    review_reason TEXT NULL,
                    CONSTRAINT CK_promoter_payment_batch_lines_review CHECK (
                        (decision = 'Included'
                            AND (proposed_amount_centimes = available_at_draft_centimes
                                OR COALESCE(length(trim(review_reason)), 0) > 0))
                        OR
                        (decision IN ('Excluded', 'Deferred') AND COALESCE(length(trim(review_reason)), 0) > 0)
                    ),
                    FOREIGN KEY (batch_id) REFERENCES promoter_payment_batches(id) ON DELETE RESTRICT,
                    FOREIGN KEY (allocation_entry_id) REFERENCES sdc_client_ledger_entries(id) ON DELETE RESTRICT,
                    FOREIGN KEY (source_ledger_entry_id, treasury_account_id)
                        REFERENCES ledger_entries(id, treasury_account_id) ON DELETE RESTRICT,
                    FOREIGN KEY (treasury_account_id) REFERENCES treasury_accounts(id) ON DELETE RESTRICT,
                    FOREIGN KEY (client_party_id) REFERENCES parties(id) ON DELETE RESTRICT,
                    FOREIGN KEY (office_file_id) REFERENCES office_files(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_promoter_payment_batch_lines_batch_allocation
                    ON promoter_payment_batch_lines(batch_id, allocation_entry_id);
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_promoter_payment_batch_lines_allocation
                    ON promoter_payment_batch_lines(allocation_entry_id);
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_promoter_payment_batch_lines_batch_decision
                    ON promoter_payment_batch_lines(batch_id, decision);
                """,
                """
                CREATE TABLE IF NOT EXISTS promoter_payment_batch_line_events (
                    id TEXT NOT NULL PRIMARY KEY,
                    batch_id TEXT NOT NULL,
                    line_id TEXT NOT NULL,
                    sequence INTEGER NOT NULL CHECK (sequence > 0),
                    event_type TEXT NOT NULL CHECK (event_type IN ('Reviewed')),
                    previous_decision TEXT NULL CHECK (
                        previous_decision IS NULL OR previous_decision IN ('Included', 'Excluded', 'Deferred')
                    ),
                    new_decision TEXT NOT NULL CHECK (new_decision IN ('Included', 'Excluded', 'Deferred')),
                    previous_amount_centimes INTEGER NOT NULL CHECK (previous_amount_centimes > 0),
                    new_amount_centimes INTEGER NOT NULL CHECK (new_amount_centimes > 0),
                    reason TEXT NULL,
                    recorded_at_utc_unix_ms INTEGER NOT NULL CHECK (recorded_at_utc_unix_ms > 0),
                    FOREIGN KEY (batch_id) REFERENCES promoter_payment_batches(id) ON DELETE RESTRICT,
                    FOREIGN KEY (line_id) REFERENCES promoter_payment_batch_lines(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_promoter_payment_batch_line_events_sequence
                    ON promoter_payment_batch_line_events(line_id, sequence);
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_batch_lines_insert_draft_only
                BEFORE INSERT ON promoter_payment_batch_lines
                WHEN COALESCE((SELECT status FROM promoter_payment_batches WHERE id = NEW.batch_id), '') <> 'Draft'
                BEGIN
                    SELECT RAISE(ABORT, 'Promoter batch lines can only be inserted into a draft batch.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_batch_lines_update_draft_only
                BEFORE UPDATE ON promoter_payment_batch_lines
                WHEN COALESCE((SELECT status FROM promoter_payment_batches WHERE id = OLD.batch_id), '') <> 'Draft'
                BEGIN
                    SELECT RAISE(ABORT, 'Approved or closed promoter batch lines are immutable.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_batch_lines_delete_draft_only
                BEFORE DELETE ON promoter_payment_batch_lines
                WHEN COALESCE((SELECT status FROM promoter_payment_batches WHERE id = OLD.batch_id), '') <> 'Draft'
                BEGIN
                    SELECT RAISE(ABORT, 'Approved or closed promoter batch lines cannot be deleted.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_batch_lines_review_reason_insert
                BEFORE INSERT ON promoter_payment_batch_lines
                WHEN (
                    (NEW.decision IN ('Excluded', 'Deferred')
                        OR (NEW.decision = 'Included' AND NEW.proposed_amount_centimes < NEW.available_at_draft_centimes))
                    AND COALESCE(length(trim(NEW.review_reason)), 0) = 0
                )
                BEGIN
                    SELECT RAISE(ABORT, 'A review reason is required for excluded, deferred or partially included items.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_batch_lines_review_reason_update
                BEFORE UPDATE ON promoter_payment_batch_lines
                WHEN (
                    (NEW.decision IN ('Excluded', 'Deferred')
                        OR (NEW.decision = 'Included' AND NEW.proposed_amount_centimes < NEW.available_at_draft_centimes))
                    AND COALESCE(length(trim(NEW.review_reason)), 0) = 0
                )
                BEGIN
                    SELECT RAISE(ABORT, 'A review reason is required for excluded, deferred or partially included items.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_batch_line_events_insert_draft_only
                BEFORE INSERT ON promoter_payment_batch_line_events
                WHEN COALESCE((SELECT status FROM promoter_payment_batches WHERE id = NEW.batch_id), '') <> 'Draft'
                BEGIN
                    SELECT RAISE(ABORT, 'Review events can only be appended to a draft batch.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_batch_line_events_no_update
                BEFORE UPDATE ON promoter_payment_batch_line_events
                BEGIN
                    SELECT RAISE(ABORT, 'Promoter batch review events are append-only.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_batch_line_events_no_delete
                BEFORE DELETE ON promoter_payment_batch_line_events
                BEGIN
                    SELECT RAISE(ABORT, 'Promoter batch review events are append-only.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_batches_approve_validated
                BEFORE UPDATE OF status ON promoter_payment_batches
                WHEN NEW.status = 'Approved' AND OLD.status = 'Draft'
                BEGIN
                    SELECT CASE
                        WHEN NEW.total_amount_centimes <= 0
                        THEN RAISE(ABORT, 'An approved promoter batch must have a positive total.')
                    END;
                    SELECT CASE
                        WHEN NEW.total_amount_centimes <> COALESCE((
                            SELECT SUM(proposed_amount_centimes)
                            FROM promoter_payment_batch_lines
                            WHERE batch_id = NEW.id AND decision = 'Included'
                        ), 0)
                        THEN RAISE(ABORT, 'Approved promoter batch total must equal the included line total.')
                    END;
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_batches_approved_immutable
                BEFORE UPDATE ON promoter_payment_batches
                WHEN OLD.status = 'Approved'
                BEGIN
                    SELECT RAISE(ABORT, 'An approved promoter batch is immutable.');
                END;
                """
            ]),
        new(
            13,
            "20261205_0012_promoter_payment_cheques",
            [
                """
                CREATE TABLE IF NOT EXISTS promoter_payment_cheques (
                    id TEXT NOT NULL PRIMARY KEY,
                    batch_id TEXT NOT NULL UNIQUE,
                    treasury_account_id TEXT NOT NULL,
                    payee_party_id TEXT NOT NULL,
                    cheque_number TEXT NOT NULL COLLATE NOCASE CHECK (length(trim(cheque_number)) > 0),
                    cheque_date TEXT NOT NULL CHECK (length(cheque_date) = 10),
                    amount_centimes INTEGER NOT NULL CHECK (amount_centimes > 0),
                    issued_at_utc_unix_ms INTEGER NOT NULL CHECK (issued_at_utc_unix_ms > 0),
                    FOREIGN KEY (batch_id) REFERENCES promoter_payment_batches(id) ON DELETE RESTRICT,
                    FOREIGN KEY (treasury_account_id) REFERENCES treasury_accounts(id) ON DELETE RESTRICT,
                    FOREIGN KEY (payee_party_id) REFERENCES parties(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_promoter_payment_cheques_account_number
                    ON promoter_payment_cheques(treasury_account_id, cheque_number);
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_cheques_insert_approved_batch_only
                BEFORE INSERT ON promoter_payment_cheques
                WHEN
                    COALESCE((SELECT status FROM promoter_payment_batches WHERE id = NEW.batch_id), '') <> 'Approved'
                    OR NEW.treasury_account_id <> COALESCE((
                        SELECT treasury_account_id FROM promoter_payment_batches WHERE id = NEW.batch_id
                    ), '')
                    OR NEW.payee_party_id <> COALESCE((
                        SELECT promoter_party_id FROM promoter_payment_batches WHERE id = NEW.batch_id
                    ), '')
                    OR NEW.amount_centimes <> COALESCE((
                        SELECT total_amount_centimes FROM promoter_payment_batches WHERE id = NEW.batch_id
                    ), 0)
                    OR NEW.amount_centimes <> COALESCE((
                        SELECT SUM(proposed_amount_centimes)
                        FROM promoter_payment_batch_lines
                        WHERE batch_id = NEW.batch_id AND decision = 'Included'
                    ), 0)
                    OR COALESCE((
                        SELECT code FROM treasury_accounts WHERE id = NEW.treasury_account_id
                    ), '') <> 'SDC'
                BEGIN
                    SELECT RAISE(ABORT, 'A promoter cheque must exactly match an approved SDC batch payable to its promoter.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_cheques_no_update
                BEFORE UPDATE ON promoter_payment_cheques
                BEGIN
                    SELECT RAISE(ABORT, 'Issued promoter cheques are immutable.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_cheques_no_delete
                BEFORE DELETE ON promoter_payment_cheques
                BEGIN
                    SELECT RAISE(ABORT, 'Issued promoter cheques cannot be deleted.');
                END;
                """
            ]),
        new(
            14,
            "20261205_0013_promoter_payment_cheque_lifecycle",
            [
                """
                CREATE TABLE IF NOT EXISTS promoter_payment_cheque_events (
                    id TEXT NOT NULL PRIMARY KEY,
                    cheque_id TEXT NOT NULL,
                    treasury_account_id TEXT NOT NULL,
                    sequence INTEGER NOT NULL CHECK (sequence > 0),
                    event_type TEXT NOT NULL CHECK (event_type IN ('Issued', 'Delivered', 'Cleared', 'Returned', 'Rejected', 'Cancelled')),
                    occurred_at_utc_unix_ms INTEGER NOT NULL CHECK (occurred_at_utc_unix_ms > 0),
                    recorded_at_utc_unix_ms INTEGER NOT NULL CHECK (recorded_at_utc_unix_ms > 0),
                    evidence_reference TEXT NULL,
                    notes TEXT NULL,
                    treasury_ledger_entry_id TEXT NULL,
                    CHECK (
                        (event_type = 'Issued' AND evidence_reference IS NULL AND notes IS NULL AND treasury_ledger_entry_id IS NULL)
                        OR (event_type = 'Delivered' AND COALESCE(length(trim(evidence_reference)), 0) > 0 AND treasury_ledger_entry_id IS NULL)
                        OR (event_type = 'Cleared' AND COALESCE(length(trim(evidence_reference)), 0) > 0 AND treasury_ledger_entry_id IS NOT NULL)
                        OR (event_type IN ('Returned', 'Rejected', 'Cancelled') AND COALESCE(length(trim(notes)), 0) > 0 AND treasury_ledger_entry_id IS NULL)
                    ),
                    FOREIGN KEY (cheque_id) REFERENCES promoter_payment_cheques(id) ON DELETE RESTRICT,
                    FOREIGN KEY (treasury_account_id) REFERENCES treasury_accounts(id) ON DELETE RESTRICT,
                    FOREIGN KEY (treasury_ledger_entry_id, treasury_account_id)
                        REFERENCES ledger_entries(id, treasury_account_id) ON DELETE RESTRICT
                );
                """,
                """
                INSERT INTO promoter_payment_cheque_events (
                    id, cheque_id, treasury_account_id, sequence, event_type,
                    occurred_at_utc_unix_ms, recorded_at_utc_unix_ms,
                    evidence_reference, notes, treasury_ledger_entry_id
                )
                SELECT
                    lower(hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-' ||
                        hex(randomblob(2)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(6))),
                    cheque.id,
                    cheque.treasury_account_id,
                    1,
                    'Issued',
                    cheque.issued_at_utc_unix_ms,
                    cheque.issued_at_utc_unix_ms,
                    NULL,
                    NULL,
                    NULL
                FROM promoter_payment_cheques AS cheque;
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_promoter_payment_cheque_events_sequence
                    ON promoter_payment_cheque_events(cheque_id, sequence);
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_promoter_payment_cheque_events_ledger_entry
                    ON promoter_payment_cheque_events(treasury_ledger_entry_id)
                    WHERE treasury_ledger_entry_id IS NOT NULL;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_cheque_events_validate_insert
                BEFORE INSERT ON promoter_payment_cheque_events
                WHEN
                    NEW.treasury_account_id <> COALESCE((
                        SELECT treasury_account_id FROM promoter_payment_cheques WHERE id = NEW.cheque_id
                    ), '')
                    OR NEW.sequence <> COALESCE((
                        SELECT MAX(sequence) + 1 FROM promoter_payment_cheque_events WHERE cheque_id = NEW.cheque_id
                    ), 1)
                    OR (NEW.sequence = 1 AND NEW.event_type <> 'Issued')
                    OR (NEW.sequence > 1 AND NOT EXISTS (
                        SELECT 1
                        FROM promoter_payment_cheque_events AS previous
                        WHERE previous.cheque_id = NEW.cheque_id
                            AND previous.sequence = NEW.sequence - 1
                            AND (
                                (previous.event_type = 'Issued' AND NEW.event_type IN ('Delivered', 'Returned', 'Rejected', 'Cancelled'))
                                OR (previous.event_type = 'Delivered' AND NEW.event_type IN ('Cleared', 'Returned', 'Rejected'))
                            )
                    ))
                    OR (NEW.event_type = 'Cleared' AND NOT EXISTS (
                        SELECT 1
                        FROM ledger_entries AS entry
                        INNER JOIN treasury_accounts AS account ON account.id = entry.treasury_account_id
                        INNER JOIN promoter_payment_cheques AS cheque ON cheque.id = NEW.cheque_id
                        WHERE entry.id = NEW.treasury_ledger_entry_id
                            AND entry.treasury_account_id = NEW.treasury_account_id
                            AND entry.status = 'Posted'
                            AND entry.direction = 'Disbursement'
                            AND entry.amount_centimes = cheque.amount_centimes
                            AND account.code = 'SDC'
                    ))
                BEGIN
                    SELECT RAISE(ABORT, 'Invalid promoter cheque lifecycle event or clearing ledger entry.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_cheque_events_no_update
                BEFORE UPDATE ON promoter_payment_cheque_events
                BEGIN
                    SELECT RAISE(ABORT, 'Promoter cheque lifecycle events are append-only.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_cheque_events_no_delete
                BEFORE DELETE ON promoter_payment_cheque_events
                BEGIN
                    SELECT RAISE(ABORT, 'Promoter cheque lifecycle events are append-only.');
                END;
                """
            ]),
        new(
            15,
            "20261205_0014_office_deposit_sdc_source_receipt",
            [
                """
                ALTER TABLE office_deposits
                    ADD COLUMN source_ledger_entry_id TEXT NULL;
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_office_deposits_source_ledger_entry
                    ON office_deposits(source_ledger_entry_id)
                    WHERE source_ledger_entry_id IS NOT NULL;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_office_deposits_source_receipt_validate_insert
                BEFORE INSERT ON office_deposits
                WHEN
                    (COALESCE((
                        SELECT code FROM treasury_accounts WHERE id = NEW.treasury_account_id
                    ), '') = 'SDC' AND NEW.source_ledger_entry_id IS NULL)
                    OR (NEW.source_ledger_entry_id IS NOT NULL AND NOT EXISTS (
                        SELECT 1
                        FROM ledger_entries AS entry
                        INNER JOIN treasury_accounts AS account
                            ON account.id = entry.treasury_account_id
                        WHERE entry.id = NEW.source_ledger_entry_id
                            AND entry.treasury_account_id = NEW.treasury_account_id
                            AND entry.status = 'Posted'
                            AND entry.direction = 'Receipt'
                            AND entry.amount_centimes = NEW.original_amount_centimes
                            AND account.code = 'SDC'
                    ))
                BEGIN
                    SELECT RAISE(ABORT, 'A new SDC deposit requires an exact posted SDC receipt as its source.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_office_deposits_source_receipt_validate_update
                BEFORE UPDATE OF source_ledger_entry_id, treasury_account_id, original_amount_centimes ON office_deposits
                WHEN
                    (OLD.source_ledger_entry_id IS NOT NULL
                        AND NEW.source_ledger_entry_id IS NOT OLD.source_ledger_entry_id)
                    OR (COALESCE((
                        SELECT code FROM treasury_accounts WHERE id = NEW.treasury_account_id
                    ), '') = 'SDC' AND NEW.source_ledger_entry_id IS NULL)
                    OR (NEW.source_ledger_entry_id IS NOT NULL AND NOT EXISTS (
                        SELECT 1
                        FROM ledger_entries AS entry
                        INNER JOIN treasury_accounts AS account
                            ON account.id = entry.treasury_account_id
                        WHERE entry.id = NEW.source_ledger_entry_id
                            AND entry.treasury_account_id = NEW.treasury_account_id
                            AND entry.status = 'Posted'
                            AND entry.direction = 'Receipt'
                            AND entry.amount_centimes = NEW.original_amount_centimes
                            AND account.code = 'SDC'
                    ))
                BEGIN
                    SELECT RAISE(ABORT, 'A deposit source receipt is immutable and every new SDC deposit must have an exact source.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_office_deposits_source_receipt_no_update
                BEFORE UPDATE OF treasury_account_id, direction, amount_centimes, status ON ledger_entries
                WHEN EXISTS (
                    SELECT 1 FROM office_deposits
                    WHERE source_ledger_entry_id = OLD.id
                )
                AND (
                    NEW.treasury_account_id <> OLD.treasury_account_id
                    OR NEW.direction <> OLD.direction
                    OR NEW.amount_centimes <> OLD.amount_centimes
                    OR NEW.status <> OLD.status
                )
                BEGIN
                    SELECT RAISE(ABORT, 'A ledger entry linked as a deposit source cannot change its account, direction, amount or status.');
                END;
                CREATE TRIGGER IF NOT EXISTS TR_office_deposits_source_receipt_no_delete
                BEFORE DELETE ON ledger_entries
                WHEN EXISTS (
                    SELECT 1 FROM office_deposits
                    WHERE source_ledger_entry_id = OLD.id
                )
                BEGIN
                    SELECT RAISE(ABORT, 'A ledger entry linked as a deposit source cannot be deleted.');
                END;
                """
            ]),

        new(
            16,
            "20261205_0015_promoter_net_deposit_batch_reservation",
            [
                """
                CREATE TABLE IF NOT EXISTS promoter_payment_batch_deposit_net_lines (
                    id TEXT NOT NULL PRIMARY KEY,
                    batch_id TEXT NOT NULL,
                    deposit_id TEXT NOT NULL,
                    settlement_cheque_id TEXT NOT NULL,
                    source_ledger_entry_id TEXT NOT NULL,
                    treasury_account_id TEXT NOT NULL,
                    office_file_id TEXT NOT NULL,
                    source_date TEXT NOT NULL,
                    source_reference TEXT NOT NULL,
                    funding_reference TEXT NULL,
                    funding_party_name TEXT NULL,
                    source_amount_centimes INTEGER NOT NULL CHECK (source_amount_centimes > 0),
                    tax_amount_centimes INTEGER NOT NULL CHECK (tax_amount_centimes >= 0),
                    net_amount_centimes INTEGER NOT NULL CHECK (net_amount_centimes > 0),
                    available_at_draft_centimes INTEGER NOT NULL CHECK (available_at_draft_centimes > 0),
                    proposed_amount_centimes INTEGER NOT NULL CHECK (proposed_amount_centimes > 0),
                    reserved_at_approval_centimes INTEGER NULL CHECK (reserved_at_approval_centimes = 0),
                    available_at_approval_centimes INTEGER NULL CHECK (available_at_approval_centimes >= 0),
                    decision TEXT NOT NULL CHECK (decision IN ('Included', 'Excluded', 'Deferred')),
                    review_reason TEXT NULL,
                    CHECK (source_amount_centimes = tax_amount_centimes + net_amount_centimes),
                    CHECK (available_at_draft_centimes = net_amount_centimes
                        AND proposed_amount_centimes = net_amount_centimes),
                    CHECK (available_at_approval_centimes IS NULL
                        OR available_at_approval_centimes = net_amount_centimes),
                    CONSTRAINT CK_promoter_payment_batch_deposit_net_lines_review CHECK (
                        (decision = 'Included' AND proposed_amount_centimes = net_amount_centimes)
                        OR (decision IN ('Excluded', 'Deferred') AND COALESCE(length(trim(review_reason)), 0) > 0)
                    ),
                    FOREIGN KEY (batch_id) REFERENCES promoter_payment_batches(id) ON DELETE RESTRICT,
                    FOREIGN KEY (deposit_id) REFERENCES office_deposits(id) ON DELETE RESTRICT,
                    FOREIGN KEY (settlement_cheque_id, treasury_account_id)
                        REFERENCES deposit_settlement_cheques(id, treasury_account_id) ON DELETE RESTRICT,
                    FOREIGN KEY (source_ledger_entry_id, treasury_account_id)
                        REFERENCES ledger_entries(id, treasury_account_id) ON DELETE RESTRICT,
                    FOREIGN KEY (treasury_account_id) REFERENCES treasury_accounts(id) ON DELETE RESTRICT,
                    FOREIGN KEY (office_file_id) REFERENCES office_files(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_promoter_payment_batch_deposit_net_lines_batch_cheque
                    ON promoter_payment_batch_deposit_net_lines(batch_id, settlement_cheque_id);
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_promoter_payment_batch_deposit_net_lines_cheque
                    ON promoter_payment_batch_deposit_net_lines(settlement_cheque_id);
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_promoter_payment_batch_deposit_net_lines_batch_decision
                    ON promoter_payment_batch_deposit_net_lines(batch_id, decision);
                """,
                """
                CREATE TABLE IF NOT EXISTS promoter_payment_batch_deposit_net_line_events (
                    id TEXT NOT NULL PRIMARY KEY,
                    batch_id TEXT NOT NULL,
                    line_id TEXT NOT NULL,
                    sequence INTEGER NOT NULL CHECK (sequence > 0),
                    event_type TEXT NOT NULL CHECK (event_type IN ('Reviewed')),
                    previous_decision TEXT NULL CHECK (
                        previous_decision IS NULL OR previous_decision IN ('Included', 'Excluded', 'Deferred')
                    ),
                    new_decision TEXT NOT NULL CHECK (new_decision IN ('Included', 'Excluded', 'Deferred')),
                    previous_amount_centimes INTEGER NOT NULL CHECK (previous_amount_centimes > 0),
                    new_amount_centimes INTEGER NOT NULL CHECK (new_amount_centimes > 0),
                    reason TEXT NULL,
                    recorded_at_utc_unix_ms INTEGER NOT NULL CHECK (recorded_at_utc_unix_ms > 0),
                    FOREIGN KEY (batch_id) REFERENCES promoter_payment_batches(id) ON DELETE RESTRICT,
                    FOREIGN KEY (line_id) REFERENCES promoter_payment_batch_deposit_net_lines(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_promoter_payment_batch_deposit_net_line_events_sequence
                    ON promoter_payment_batch_deposit_net_line_events(line_id, sequence);
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_batch_deposit_net_lines_insert_draft_only
                BEFORE INSERT ON promoter_payment_batch_deposit_net_lines
                WHEN COALESCE((SELECT status FROM promoter_payment_batches WHERE id = NEW.batch_id), '') <> 'Draft'
                    OR NOT EXISTS (
                        SELECT 1
                        FROM promoter_payment_batches AS batch
                        INNER JOIN office_deposits AS deposit ON deposit.id = NEW.deposit_id
                        INNER JOIN deposit_settlements AS settlement ON settlement.deposit_id = deposit.id
                        INNER JOIN deposit_settlement_cheques AS cheque
                            ON cheque.id = NEW.settlement_cheque_id
                            AND cheque.settlement_id = settlement.id
                            AND cheque.treasury_account_id = deposit.treasury_account_id
                        INNER JOIN ledger_entries AS source
                            ON source.id = NEW.source_ledger_entry_id
                            AND source.treasury_account_id = NEW.treasury_account_id
                        INNER JOIN treasury_accounts AS account ON account.id = NEW.treasury_account_id
                        WHERE batch.id = NEW.batch_id
                            AND batch.promoter_party_id = deposit.rights_holder_party_id
                            AND (deposit.beneficiary_party_id IS NULL
                                OR deposit.beneficiary_party_id = batch.promoter_party_id)
                            AND batch.treasury_account_id = NEW.treasury_account_id
                            AND account.code = 'SDC'
                            AND deposit.treasury_account_id = NEW.treasury_account_id
                            AND deposit.office_file_id = NEW.office_file_id
                            AND deposit.status = 'SettlementPrepared'
                            AND deposit.source_ledger_entry_id = NEW.source_ledger_entry_id
                            AND deposit.original_amount_centimes = NEW.source_amount_centimes
                            AND settlement.original_amount_centimes = NEW.source_amount_centimes
                            AND settlement.tax_amount_centimes = NEW.tax_amount_centimes
                            AND settlement.net_amount_centimes = NEW.net_amount_centimes
                            AND cheque.cheque_type = 'Net'
                            AND cheque.payee_party_id = deposit.rights_holder_party_id
                            AND cheque.amount_centimes = NEW.net_amount_centimes
                            AND source.status = 'Posted'
                            AND source.direction = 'Receipt'
                            AND source.amount_centimes = NEW.source_amount_centimes
                            AND NEW.available_at_draft_centimes = NEW.net_amount_centimes
                            AND NEW.proposed_amount_centimes = NEW.net_amount_centimes
                    )
                BEGIN
                    SELECT RAISE(ABORT, 'A deposit-net batch line must match an eligible SDC net settlement cheque and its exact posted source receipt.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_batch_deposit_net_lines_update_draft_only
                BEFORE UPDATE ON promoter_payment_batch_deposit_net_lines
                WHEN COALESCE((SELECT status FROM promoter_payment_batches WHERE id = OLD.batch_id), '') <> 'Draft'
                BEGIN
                    SELECT RAISE(ABORT, 'Approved deposit-net batch lines are immutable.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_batch_deposit_net_lines_delete_draft_only
                BEFORE DELETE ON promoter_payment_batch_deposit_net_lines
                WHEN COALESCE((SELECT status FROM promoter_payment_batches WHERE id = OLD.batch_id), '') <> 'Draft'
                BEGIN
                    SELECT RAISE(ABORT, 'Approved deposit-net batch lines cannot be deleted.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_batch_deposit_net_line_events_insert_draft_only
                BEFORE INSERT ON promoter_payment_batch_deposit_net_line_events
                WHEN COALESCE((SELECT status FROM promoter_payment_batches WHERE id = NEW.batch_id), '') <> 'Draft'
                    OR NEW.sequence <> COALESCE((
                        SELECT MAX(sequence) + 1
                        FROM promoter_payment_batch_deposit_net_line_events
                        WHERE line_id = NEW.line_id
                    ), 1)
                BEGIN
                    SELECT RAISE(ABORT, 'Deposit-net review events can only append to a draft line using the next sequence.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_batch_deposit_net_line_events_no_update
                BEFORE UPDATE ON promoter_payment_batch_deposit_net_line_events
                BEGIN
                    SELECT RAISE(ABORT, 'Deposit-net review events are append-only.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_batch_deposit_net_line_events_no_delete
                BEFORE DELETE ON promoter_payment_batch_deposit_net_line_events
                BEGIN
                    SELECT RAISE(ABORT, 'Deposit-net review events are append-only.');
                END;
                """,
                """
                CREATE TABLE IF NOT EXISTS deposit_settlement_cheque_batch_events (
                    id TEXT NOT NULL PRIMARY KEY,
                    cheque_id TEXT NOT NULL,
                    treasury_account_id TEXT NOT NULL,
                    sequence INTEGER NOT NULL CHECK (sequence > 0),
                    event_type TEXT NOT NULL CHECK (
                        event_type IN ('ConsolidatedIntoPromoterBatch', 'PaidThroughPromoterBatch')
                    ),
                    occurred_at_utc_unix_ms INTEGER NOT NULL CHECK (occurred_at_utc_unix_ms > 0),
                    recorded_at_utc_unix_ms INTEGER NOT NULL CHECK (recorded_at_utc_unix_ms > 0),
                    promoter_payment_batch_id TEXT NOT NULL,
                    promoter_payment_batch_line_id TEXT NOT NULL,
                    promoter_payment_cheque_id TEXT NULL,
                    evidence_reference TEXT NULL,
                    CHECK (
                        (event_type = 'ConsolidatedIntoPromoterBatch'
                            AND promoter_payment_cheque_id IS NULL
                            AND evidence_reference IS NULL)
                        OR
                        (event_type = 'PaidThroughPromoterBatch'
                            AND promoter_payment_cheque_id IS NOT NULL
                            AND COALESCE(length(trim(evidence_reference)), 0) > 0)
                    ),
                    FOREIGN KEY (cheque_id, treasury_account_id)
                        REFERENCES deposit_settlement_cheques(id, treasury_account_id) ON DELETE RESTRICT,
                    FOREIGN KEY (promoter_payment_batch_id)
                        REFERENCES promoter_payment_batches(id) ON DELETE RESTRICT,
                    FOREIGN KEY (promoter_payment_batch_line_id)
                        REFERENCES promoter_payment_batch_deposit_net_lines(id) ON DELETE RESTRICT,
                    FOREIGN KEY (promoter_payment_cheque_id)
                        REFERENCES promoter_payment_cheques(id) ON DELETE RESTRICT,
                    FOREIGN KEY (treasury_account_id) REFERENCES treasury_accounts(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_deposit_settlement_cheque_batch_events_sequence
                    ON deposit_settlement_cheque_batch_events(cheque_id, sequence);
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_deposit_settlement_cheque_batch_events_consolidated
                    ON deposit_settlement_cheque_batch_events(cheque_id)
                    WHERE event_type = 'ConsolidatedIntoPromoterBatch';
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_deposit_settlement_cheque_batch_events_paid
                    ON deposit_settlement_cheque_batch_events(cheque_id)
                    WHERE event_type = 'PaidThroughPromoterBatch';
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_deposit_settlement_cheque_batch_events_validate_insert
                BEFORE INSERT ON deposit_settlement_cheque_batch_events
                WHEN
                    NEW.sequence <> COALESCE((
                        SELECT MAX(sequence) + 1
                        FROM deposit_settlement_cheque_batch_events
                        WHERE cheque_id = NEW.cheque_id
                    ), 1)
                    OR (NEW.event_type = 'ConsolidatedIntoPromoterBatch' AND (
                        NEW.sequence <> 1
                        OR NOT EXISTS (
                            SELECT 1
                            FROM promoter_payment_batch_deposit_net_lines AS line
                            INNER JOIN promoter_payment_batches AS batch
                                ON batch.id = line.batch_id
                            INNER JOIN deposit_settlement_cheques AS cheque
                                ON cheque.id = line.settlement_cheque_id
                                AND cheque.treasury_account_id = line.treasury_account_id
                            INNER JOIN deposit_settlements AS settlement
                                ON settlement.id = cheque.settlement_id
                            INNER JOIN office_deposits AS deposit
                                ON deposit.id = settlement.deposit_id
                            INNER JOIN ledger_entries AS source
                                ON source.id = deposit.source_ledger_entry_id
                                AND source.treasury_account_id = deposit.treasury_account_id
                            INNER JOIN treasury_accounts AS account
                                ON account.id = deposit.treasury_account_id
                            WHERE line.id = NEW.promoter_payment_batch_line_id
                                AND line.batch_id = NEW.promoter_payment_batch_id
                                AND line.settlement_cheque_id = NEW.cheque_id
                                AND line.decision = 'Included'
                                AND line.proposed_amount_centimes = cheque.amount_centimes
                                AND line.source_ledger_entry_id = deposit.source_ledger_entry_id
                                AND batch.status = 'Draft'
                                AND batch.promoter_party_id = deposit.rights_holder_party_id
                                AND (deposit.beneficiary_party_id IS NULL
                                    OR deposit.beneficiary_party_id = batch.promoter_party_id)
                                AND batch.treasury_account_id = deposit.treasury_account_id
                                AND cheque.cheque_type = 'Net'
                                AND cheque.payee_party_id = deposit.rights_holder_party_id
                                AND deposit.status = 'SettlementPrepared'
                                AND source.status = 'Posted'
                                AND source.direction = 'Receipt'
                                AND source.amount_centimes = deposit.original_amount_centimes
                                AND settlement.original_amount_centimes = deposit.original_amount_centimes
                                AND settlement.tax_amount_centimes = line.tax_amount_centimes
                                AND settlement.net_amount_centimes = line.net_amount_centimes
                                AND account.code = 'SDC'
                                AND NOT EXISTS (
                                    SELECT 1 FROM deposit_settlement_cheque_events AS individual_event
                                    WHERE individual_event.cheque_id = NEW.cheque_id
                                )
                                AND NOT EXISTS (
                                    SELECT 1 FROM deposit_settlement_cheque_batch_events AS previous_event
                                    WHERE previous_event.cheque_id = NEW.cheque_id
                                )
                        )
                    ))
                    OR (NEW.event_type = 'PaidThroughPromoterBatch' AND (
                        NEW.sequence <> 2
                        OR NOT EXISTS (
                            SELECT 1
                            FROM deposit_settlement_cheque_batch_events AS reserved
                            INNER JOIN promoter_payment_batch_deposit_net_lines AS line
                                ON line.id = NEW.promoter_payment_batch_line_id
                            INNER JOIN promoter_payment_batches AS batch
                                ON batch.id = NEW.promoter_payment_batch_id
                            INNER JOIN promoter_payment_cheques AS aggregate_cheque
                                ON aggregate_cheque.id = NEW.promoter_payment_cheque_id
                                AND aggregate_cheque.batch_id = batch.id
                            INNER JOIN promoter_payment_cheque_events AS aggregate_event
                                ON aggregate_event.cheque_id = aggregate_cheque.id
                                AND aggregate_event.event_type = 'Cleared'
                            INNER JOIN ledger_entries AS payment_entry
                                ON payment_entry.id = aggregate_event.treasury_ledger_entry_id
                                AND payment_entry.treasury_account_id = aggregate_cheque.treasury_account_id
                            INNER JOIN treasury_accounts AS account
                                ON account.id = payment_entry.treasury_account_id
                            WHERE reserved.cheque_id = NEW.cheque_id
                                AND reserved.event_type = 'ConsolidatedIntoPromoterBatch'
                                AND reserved.promoter_payment_batch_id = NEW.promoter_payment_batch_id
                                AND reserved.promoter_payment_batch_line_id = NEW.promoter_payment_batch_line_id
                                AND line.settlement_cheque_id = NEW.cheque_id
                                AND line.batch_id = NEW.promoter_payment_batch_id
                                AND line.decision = 'Included'
                                AND batch.status = 'Approved'
                                AND aggregate_event.evidence_reference = NEW.evidence_reference
                                AND payment_entry.status = 'Posted'
                                AND payment_entry.direction = 'Disbursement'
                                AND account.code = 'SDC'
                        )
                    ))
                BEGIN
                    SELECT RAISE(ABORT, 'Invalid deposit-net reservation or aggregate clearing event.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_deposit_settlement_cheque_batch_events_no_update
                BEFORE UPDATE ON deposit_settlement_cheque_batch_events
                BEGIN
                    SELECT RAISE(ABORT, 'Deposit-net batch events are append-only.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_deposit_settlement_cheque_batch_events_no_delete
                BEFORE DELETE ON deposit_settlement_cheque_batch_events
                BEGIN
                    SELECT RAISE(ABORT, 'Deposit-net batch events are append-only.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_deposit_settlement_cheque_events_block_after_batch_reservation
                BEFORE INSERT ON deposit_settlement_cheque_events
                WHEN EXISTS (
                    SELECT 1 FROM deposit_settlement_cheque_batch_events
                    WHERE cheque_id = NEW.cheque_id
                        AND event_type = 'ConsolidatedIntoPromoterBatch'
                )
                BEGIN
                    SELECT RAISE(ABORT, 'A net settlement cheque reserved in a promoter batch cannot be issued or cleared individually.');
                END;
                """,
                """
                DROP TRIGGER IF EXISTS TR_promoter_payment_batches_approve_validated;
                """,
                """
                CREATE TRIGGER TR_promoter_payment_batches_approve_validated
                BEFORE UPDATE OF status ON promoter_payment_batches
                WHEN NEW.status = 'Approved' AND OLD.status = 'Draft'
                BEGIN
                    SELECT CASE
                        WHEN NEW.total_amount_centimes <= 0
                        THEN RAISE(ABORT, 'An approved promoter batch must have a positive total.')
                    END;
                    SELECT CASE
                        WHEN NEW.total_amount_centimes <> (
                            COALESCE((
                                SELECT SUM(proposed_amount_centimes)
                                FROM promoter_payment_batch_lines
                                WHERE batch_id = NEW.id AND decision = 'Included'
                            ), 0)
                            + COALESCE((
                                SELECT SUM(proposed_amount_centimes)
                                FROM promoter_payment_batch_deposit_net_lines
                                WHERE batch_id = NEW.id AND decision = 'Included'
                            ), 0)
                        )
                        THEN RAISE(ABORT, 'Approved promoter batch total must equal all included allocation and deposit-net lines.')
                    END;
                END;
                """,
                """
                DROP TRIGGER IF EXISTS TR_promoter_payment_cheques_insert_approved_batch_only;
                """,
                """
                CREATE TRIGGER TR_promoter_payment_cheques_insert_approved_batch_only
                BEFORE INSERT ON promoter_payment_cheques
                WHEN
                    COALESCE((SELECT status FROM promoter_payment_batches WHERE id = NEW.batch_id), '') <> 'Approved'
                    OR NEW.treasury_account_id <> COALESCE((
                        SELECT treasury_account_id FROM promoter_payment_batches WHERE id = NEW.batch_id
                    ), '')
                    OR NEW.payee_party_id <> COALESCE((
                        SELECT promoter_party_id FROM promoter_payment_batches WHERE id = NEW.batch_id
                    ), '')
                    OR NEW.amount_centimes <> COALESCE((
                        SELECT total_amount_centimes FROM promoter_payment_batches WHERE id = NEW.batch_id
                    ), 0)
                    OR NEW.amount_centimes <> (
                        COALESCE((
                            SELECT SUM(proposed_amount_centimes)
                            FROM promoter_payment_batch_lines
                            WHERE batch_id = NEW.batch_id AND decision = 'Included'
                        ), 0)
                        + COALESCE((
                            SELECT SUM(proposed_amount_centimes)
                            FROM promoter_payment_batch_deposit_net_lines
                            WHERE batch_id = NEW.batch_id AND decision = 'Included'
                        ), 0)
                    )
                    OR COALESCE((
                        SELECT code FROM treasury_accounts WHERE id = NEW.treasury_account_id
                    ), '') <> 'SDC'
                BEGIN
                    SELECT RAISE(ABORT, 'A promoter cheque must exactly match the complete approved SDC batch payable to its promoter.');
                END;
                """,
                """
                CREATE TRIGGER TR_sdc_client_ledger_entries_block_deposit_source_allocation_insert
                BEFORE INSERT ON sdc_client_ledger_entries
                WHEN NEW.entry_type = 'Allocation'
                    AND EXISTS (
                        SELECT 1 FROM office_deposits
                        WHERE source_ledger_entry_id = NEW.source_ledger_entry_id
                    )
                BEGIN
                    SELECT RAISE(ABORT, 'A deposit source receipt cannot also be allocated to a client.');
                END;
                """,
                """
                CREATE TRIGGER TR_sdc_client_ledger_entries_block_deposit_source_allocation_update
                BEFORE UPDATE OF source_ledger_entry_id, entry_type ON sdc_client_ledger_entries
                WHEN NEW.entry_type = 'Allocation'
                    AND EXISTS (
                        SELECT 1 FROM office_deposits
                        WHERE source_ledger_entry_id = NEW.source_ledger_entry_id
                    )
                BEGIN
                    SELECT RAISE(ABORT, 'A deposit source receipt cannot also be allocated to a client.');
                END;
                """,
                """
                CREATE TRIGGER TR_office_deposits_reject_preallocated_source_insert
                BEFORE INSERT ON office_deposits
                WHEN NEW.source_ledger_entry_id IS NOT NULL
                    AND EXISTS (
                        SELECT 1 FROM sdc_client_ledger_entries
                        WHERE source_ledger_entry_id = NEW.source_ledger_entry_id
                            AND entry_type = 'Allocation'
                            AND direction = 'Receipt'
                    )
                BEGIN
                    SELECT RAISE(ABORT, 'A receipt already allocated to a client cannot be linked as an office deposit source.');
                END;
                """,
                """
                CREATE TRIGGER TR_office_deposits_reject_preallocated_source_update
                BEFORE UPDATE OF source_ledger_entry_id ON office_deposits
                WHEN NEW.source_ledger_entry_id IS NOT NULL
                    AND EXISTS (
                        SELECT 1 FROM sdc_client_ledger_entries
                        WHERE source_ledger_entry_id = NEW.source_ledger_entry_id
                            AND entry_type = 'Allocation'
                            AND direction = 'Receipt'
                    )
                BEGIN
                    SELECT RAISE(ABORT, 'A receipt already allocated to a client cannot be linked as an office deposit source.');
                END;
                """
            ]),
        new(
            17,
            "20261205_0016_cross_workflow_accounting_invariants",
            [
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_deposit_settlement_cheque_events_account_number
                    ON deposit_settlement_cheque_events(treasury_account_id, cheque_number COLLATE NOCASE)
                    WHERE cheque_number IS NOT NULL;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_sdc_allocation_holds_block_deposit_source_insert
                BEFORE INSERT ON sdc_allocation_holds
                WHEN EXISTS (
                    SELECT 1 FROM office_deposits
                    WHERE source_ledger_entry_id = NEW.source_ledger_entry_id
                )
                BEGIN
                    SELECT RAISE(ABORT, 'A posted SDC receipt linked as a deposit source cannot be held for allocation.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_sdc_allocation_holds_block_deposit_source_update
                BEFORE UPDATE OF source_ledger_entry_id ON sdc_allocation_holds
                WHEN EXISTS (
                    SELECT 1 FROM office_deposits
                    WHERE source_ledger_entry_id = NEW.source_ledger_entry_id
                )
                BEGIN
                    SELECT RAISE(ABORT, 'A posted SDC receipt linked as a deposit source cannot be held for allocation.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_office_deposits_reject_held_source_insert
                BEFORE INSERT ON office_deposits
                WHEN NEW.source_ledger_entry_id IS NOT NULL
                    AND EXISTS (
                        SELECT 1
                        FROM sdc_allocation_holds AS hold
                        WHERE hold.source_ledger_entry_id = NEW.source_ledger_entry_id
                            AND hold.amount_centimes > COALESCE((
                                SELECT SUM(rel.amount_centimes)
                                FROM sdc_allocation_hold_releases AS rel
                                WHERE rel.hold_id = hold.id
                            ), 0)
                    )
                BEGIN
                    SELECT RAISE(ABORT, 'An SDC receipt with an active allocation hold cannot be linked as a deposit source.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_office_deposits_reject_held_source_update
                BEFORE UPDATE OF source_ledger_entry_id ON office_deposits
                WHEN NEW.source_ledger_entry_id IS NOT NULL
                    AND NEW.source_ledger_entry_id IS NOT OLD.source_ledger_entry_id
                    AND EXISTS (
                        SELECT 1
                        FROM sdc_allocation_holds AS hold
                        WHERE hold.source_ledger_entry_id = NEW.source_ledger_entry_id
                            AND hold.amount_centimes > COALESCE((
                                SELECT SUM(rel.amount_centimes)
                                FROM sdc_allocation_hold_releases AS rel
                                WHERE rel.hold_id = hold.id
                            ), 0)
                    )
                BEGIN
                    SELECT RAISE(ABORT, 'An SDC receipt with an active allocation hold cannot be linked as a deposit source.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_deposit_settlement_cheque_events_disbursement_exclusive_insert
                BEFORE INSERT ON deposit_settlement_cheque_events
                WHEN NEW.treasury_ledger_entry_id IS NOT NULL
                    AND (
                        EXISTS (
                            SELECT 1 FROM promoter_payment_cheque_events
                            WHERE treasury_ledger_entry_id = NEW.treasury_ledger_entry_id
                        )
                        OR EXISTS (
                            SELECT 1 FROM sdc_client_ledger_entries
                            WHERE source_ledger_entry_id = NEW.treasury_ledger_entry_id
                                AND entry_type = 'Payment'
                        )
                    )
                BEGIN
                    SELECT RAISE(ABORT, 'This posted disbursement is already linked to a promoter cheque or client payment.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_cheque_events_disbursement_exclusive_insert
                BEFORE INSERT ON promoter_payment_cheque_events
                WHEN NEW.treasury_ledger_entry_id IS NOT NULL
                    AND (
                        EXISTS (
                            SELECT 1 FROM deposit_settlement_cheque_events
                            WHERE treasury_ledger_entry_id = NEW.treasury_ledger_entry_id
                        )
                        OR EXISTS (
                            SELECT 1 FROM sdc_client_ledger_entries
                            WHERE source_ledger_entry_id = NEW.treasury_ledger_entry_id
                                AND entry_type = 'Payment'
                        )
                    )
                BEGIN
                    SELECT RAISE(ABORT, 'This posted SDC disbursement is already linked to a settlement cheque or client payment.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_sdc_client_ledger_entries_disbursement_exclusive_insert
                BEFORE INSERT ON sdc_client_ledger_entries
                WHEN NEW.entry_type = 'Payment'
                    AND (
                        EXISTS (
                            SELECT 1 FROM deposit_settlement_cheque_events
                            WHERE treasury_ledger_entry_id = NEW.source_ledger_entry_id
                        )
                        OR EXISTS (
                            SELECT 1 FROM promoter_payment_cheque_events
                            WHERE treasury_ledger_entry_id = NEW.source_ledger_entry_id
                        )
                    )
                BEGIN
                    SELECT RAISE(ABORT, 'This posted SDC disbursement is already linked to a cleared cheque and cannot be reused for a client payment.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_sdc_client_ledger_entries_disbursement_exclusive_update
                BEFORE UPDATE OF source_ledger_entry_id, entry_type ON sdc_client_ledger_entries
                WHEN NEW.entry_type = 'Payment'
                    AND (
                        EXISTS (
                            SELECT 1 FROM deposit_settlement_cheque_events
                            WHERE treasury_ledger_entry_id = NEW.source_ledger_entry_id
                        )
                        OR EXISTS (
                            SELECT 1 FROM promoter_payment_cheque_events
                            WHERE treasury_ledger_entry_id = NEW.source_ledger_entry_id
                        )
                    )
                BEGIN
                    SELECT RAISE(ABORT, 'This posted SDC disbursement is already linked to a cleared cheque and cannot be reused for a client payment.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_cheques_cross_number_unique_insert
                BEFORE INSERT ON promoter_payment_cheques
                WHEN EXISTS (
                    SELECT 1
                    FROM deposit_settlement_cheque_events AS ev
                    WHERE ev.treasury_account_id = NEW.treasury_account_id
                        AND ev.cheque_number IS NOT NULL
                        AND lower(trim(ev.cheque_number)) = lower(trim(NEW.cheque_number))
                )
                BEGIN
                    SELECT RAISE(ABORT, 'This cheque number is already registered on a deposit settlement cheque for the same treasury account.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_deposit_settlement_cheque_events_cross_number_unique_insert
                BEFORE INSERT ON deposit_settlement_cheque_events
                WHEN NEW.cheque_number IS NOT NULL
                    AND EXISTS (
                        SELECT 1
                        FROM promoter_payment_cheques AS pc
                        WHERE pc.treasury_account_id = NEW.treasury_account_id
                            AND lower(trim(pc.cheque_number)) = lower(trim(NEW.cheque_number))
                    )
                BEGIN
                    SELECT RAISE(ABORT, 'This cheque number is already registered on a promoter payment cheque for the same treasury account.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_batches_cancel_draft_only
                BEFORE UPDATE OF status ON promoter_payment_batches
                WHEN NEW.status = 'Cancelled' AND (OLD.status <> 'Draft' OR NEW.approved_at_utc_unix_ms IS NOT NULL)
                BEGIN
                    SELECT RAISE(ABORT, 'Only a draft promoter batch can be cancelled.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_batches_cancelled_immutable
                BEFORE UPDATE ON promoter_payment_batches
                WHEN OLD.status = 'Cancelled'
                BEGIN
                    SELECT RAISE(ABORT, 'A cancelled promoter batch is immutable.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_promoter_payment_batches_no_delete
                BEFORE DELETE ON promoter_payment_batches
                BEGIN
                    SELECT RAISE(ABORT, 'Promoter payment batches cannot be deleted.');
                END;
                """
            ]),
        new(
            18,
            "20261205_0017_treasury_payment_method_office_profile_audit_log",
            [
                """
                ALTER TABLE ledger_entries ADD COLUMN payment_method TEXT NULL
                    CHECK (payment_method IS NULL
                        OR payment_method IN ('Cash', 'BankTransfer', 'Cheque', 'CertifiedCheque', 'Card', 'Other', 'Unknown'));
                """,
                """
                CREATE TABLE IF NOT EXISTS office_profile (
                    id TEXT NOT NULL PRIMARY KEY,
                    office_name TEXT NOT NULL DEFAULT '',
                    notary_name TEXT NOT NULL DEFAULT '',
                    address TEXT NOT NULL DEFAULT '',
                    wilaya TEXT NOT NULL DEFAULT '',
                    tax_id TEXT NOT NULL DEFAULT '',
                    updated_at_utc_unix_ms INTEGER NOT NULL CHECK (updated_at_utc_unix_ms > 0),
                    CONSTRAINT CK_office_profile_single_row CHECK (id = 'office-profile')
                );
                """,
                """
                CREATE TABLE IF NOT EXISTS audit_log (
                    id TEXT NOT NULL PRIMARY KEY,
                    occurred_at_utc_unix_ms INTEGER NOT NULL CHECK (occurred_at_utc_unix_ms > 0),
                    action TEXT NOT NULL CHECK (length(trim(action)) > 0),
                    entity_type TEXT NULL,
                    entity_id TEXT NULL,
                    detail TEXT NULL,
                    outcome TEXT NOT NULL CHECK (outcome IN ('Success', 'Failure')),
                    http_status INTEGER NULL
                );
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_audit_log_occurred_at
                    ON audit_log(occurred_at_utc_unix_ms);
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_audit_log_no_update
                BEFORE UPDATE ON audit_log
                BEGIN
                    SELECT RAISE(ABORT, 'The operations audit log is append-only.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_audit_log_no_delete
                BEFORE DELETE ON audit_log
                BEGIN
                    SELECT RAISE(ABORT, 'The operations audit log is append-only.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_ledger_entries_no_delete
                BEFORE DELETE ON ledger_entries
                BEGIN
                    SELECT RAISE(ABORT, 'Treasury ledger entries are append-only and cannot be deleted.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_ledger_entries_immutable_core
                BEFORE UPDATE OF treasury_account_id, direction, amount_centimes, occurred_on ON ledger_entries
                WHEN NEW.treasury_account_id <> OLD.treasury_account_id
                    OR NEW.direction <> OLD.direction
                    OR NEW.amount_centimes <> OLD.amount_centimes
                    OR NEW.occurred_on <> OLD.occurred_on
                BEGIN
                    SELECT RAISE(ABORT, 'Treasury ledger entry account, direction, amount and date are immutable.');
                END;
                """
            ]),
        new(
            19,
            "20261205_0018_notifications_document_templates",
            [
                """
                CREATE TABLE IF NOT EXISTS notifications (
                    id TEXT NOT NULL PRIMARY KEY,
                    kind TEXT NOT NULL CHECK (length(trim(kind)) > 0),
                    severity TEXT NOT NULL CHECK (severity IN ('Info', 'Warning', 'Critical')),
                    title TEXT NOT NULL CHECK (length(trim(title)) > 0),
                    body TEXT NOT NULL,
                    entity_type TEXT NULL,
                    entity_id TEXT NULL,
                    dedupe_key TEXT NOT NULL UNIQUE,
                    created_at_utc_unix_ms INTEGER NOT NULL CHECK (created_at_utc_unix_ms > 0),
                    read_at_utc_unix_ms INTEGER NULL,
                    due_on TEXT NULL
                );
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_notifications_created_at
                    ON notifications(created_at_utc_unix_ms);
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_notifications_unread
                    ON notifications(read_at_utc_unix_ms)
                    WHERE read_at_utc_unix_ms IS NULL;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_notifications_identity_immutable
                BEFORE UPDATE ON notifications
                WHEN OLD.id <> NEW.id OR OLD.kind <> NEW.kind
                    OR OLD.dedupe_key <> NEW.dedupe_key
                    OR OLD.created_at_utc_unix_ms <> NEW.created_at_utc_unix_ms
                BEGIN
                    SELECT RAISE(ABORT, 'Notification identity and creation time are immutable; only presentation and read state may change.');
                END;
                """,
                """
                CREATE TABLE IF NOT EXISTS document_templates (
                    id TEXT NOT NULL PRIMARY KEY,
                    code TEXT NOT NULL UNIQUE CHECK (length(trim(code)) > 0),
                    name TEXT NOT NULL CHECK (length(trim(name)) > 0),
                    category TEXT NOT NULL CHECK (category IN ('Statement', 'Letter', 'Report', 'Notice', 'Form')),
                    paper_size TEXT NOT NULL CHECK (paper_size IN ('A4', 'A5')),
                    orientation TEXT NOT NULL CHECK (orientation IN ('Portrait', 'Landscape')),
                    body_html TEXT NOT NULL,
                    is_active INTEGER NOT NULL CHECK (is_active IN (0, 1)),
                    version INTEGER NOT NULL CHECK (version > 0),
                    created_at_utc_unix_ms INTEGER NOT NULL CHECK (created_at_utc_unix_ms > 0),
                    updated_at_utc_unix_ms INTEGER NOT NULL CHECK (updated_at_utc_unix_ms > 0)
                );
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_document_templates_code
                    ON document_templates(code COLLATE NOCASE);
                """,
                """
                INSERT OR IGNORE INTO document_templates
                    (id, code, name, category, paper_size, orientation, body_html, is_active, version,
                     created_at_utc_unix_ms, updated_at_utc_unix_ms)
                VALUES (
                    '11111111-1111-1111-1111-111111111101',
                    'client-statement',
                    'كشف حساب زبون',
                    'Statement',
                    'A4',
                    'Portrait',
                    '<h1 class="doc-title">كشف حساب زبون</h1>
                <p class="doc-subtitle">الزبون: <strong>{{party.name}}</strong> — النوع: {{party.type}}</p>
                <table class="doc-table">
                <thead><tr><th>#</th><th>التاريخ</th><th>النوع</th><th>المبلغ (دج)</th><th>المرجع</th><th>الملف</th></tr></thead>
                <tbody>
                {{#each entries}}
                <tr><td>{{index}}</td><td>{{date}}</td><td>{{type}}</td><td class="num">{{amount}}</td><td>{{reference}}</td><td>{{file}}</td></tr>
                {{/each}}
                </tbody>
                </table>
                <p class="doc-totals">إجمالي التخصيصات: <strong>{{totals.allocations}}</strong> دج — إجمالي الدفعات: <strong>{{totals.payments}}</strong> دج — الرصيد المستحق: <strong>{{totals.balance}}</strong> دج</p>
                <p class="doc-note">هذا الكشف صادر آلياً عن نظام ComptaOPN المحلي ولا يحتاج إلى توقيع إضافي.</p>',
                    1,
                    1,
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000,
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000
                );
                """,
                """
                INSERT OR IGNORE INTO document_templates
                    (id, code, name, category, paper_size, orientation, body_html, is_active, version,
                     created_at_utc_unix_ms, updated_at_utc_unix_ms)
                VALUES (
                    '11111111-1111-1111-1111-111111111102',
                    'file-statement',
                    'كشف حساب ملف توثيق',
                    'Statement',
                    'A4',
                    'Portrait',
                    '<h1 class="doc-title">كشف حساب ملف توثيق</h1>
                <p class="doc-subtitle">الملف: <strong>{{file.reference}}</strong> — {{file.title}} — الحالة: {{file.status}}</p>
                <table class="doc-table">
                <thead><tr><th>#</th><th>التاريخ</th><th>الزبون</th><th>النوع</th><th>المبلغ (دج)</th><th>المرجع</th></tr></thead>
                <tbody>
                {{#each entries}}
                <tr><td>{{index}}</td><td>{{date}}</td><td>{{party}}</td><td>{{type}}</td><td class="num">{{amount}}</td><td>{{reference}}</td></tr>
                {{/each}}
                </tbody>
                </table>
                <p class="doc-totals">إجمالي التخصيصات: <strong>{{totals.allocations}}</strong> دج — إجمالي الدفعات: <strong>{{totals.payments}}</strong> دج — الرصيد المستحق: <strong>{{totals.balance}}</strong> دج</p>',
                    1,
                    1,
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000,
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000
                );
                """,
                """
                INSERT OR IGNORE INTO document_templates
                    (id, code, name, category, paper_size, orientation, body_html, is_active, version,
                     created_at_utc_unix_ms, updated_at_utc_unix_ms)
                VALUES (
                    '11111111-1111-1111-1111-111111111103',
                    'treasury-statement',
                    'كشف حساب الخزينة',
                    'Statement',
                    'A4',
                    'Landscape',
                    '<h1 class="doc-title">كشف حساب الخزينة — {{account.label}}</h1>
                <p class="doc-subtitle">الرصيد المرحّل الحالي: <strong>{{account.balance}}</strong> دج</p>
                <table class="doc-table">
                <thead><tr><th>#</th><th>التاريخ</th><th>الاتجاه</th><th>المبلغ (دج)</th><th>الرصيد الجديد</th><th>وسيلة الدفع</th><th>المرجع</th><th>الإثبات</th></tr></thead>
                <tbody>
                {{#each entries}}
                <tr><td>{{index}}</td><td>{{date}}</td><td>{{direction}}</td><td class="num">{{amount}}</td><td class="num">{{balance}}</td><td>{{paymentMethod}}</td><td>{{reference}}</td><td>{{evidence}}</td></tr>
                {{/each}}
                </tbody>
                </table>',
                    1,
                    1,
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000,
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000
                );
                """,
                """
                INSERT OR IGNORE INTO document_templates
                    (id, code, name, category, paper_size, orientation, body_html, is_active, version,
                     created_at_utc_unix_ms, updated_at_utc_unix_ms)
                VALUES (
                    '11111111-1111-1111-1111-111111111104',
                    'balance-letter',
                    'خطاب تأكيد رصيد',
                    'Letter',
                    'A4',
                    'Portrait',
                    '<h1 class="doc-title">خطاب تأكيد رصيد</h1>
                <p class="doc-lead">نشهد نحن {{office.notary}}، الموثّق ب{{office.wilaya}}، أن السيد(ة) <strong>{{party.name}}</strong> لديه(لها) لدى حسابات مكتبنا الرصيد الآتي:</p>
                <table class="doc-table doc-amounts">
                <tbody>
                <tr><th>المبلغ المستحق (دج)</th><td class="num">{{totals.balance}}</td></tr>
                <tr><th>إجمالي التخصيصات (دج)</th><td class="num">{{totals.allocations}}</td></tr>
                <tr><th>إجمالي الدفعات (دج)</th><td class="num">{{totals.payments}}</td></tr>
                </tbody>
                </table>
                <p class="doc-lead">وأُصدر هذا الخطاب بناءً على طلب المعني(ة) بتاريخ {{generatedOn}} للاستعمال الرسمي.</p>
                <p class="doc-sign">الموثق: {{office.notary}} — ختم المكتب</p>',
                    1,
                    1,
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000,
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000
                );
                """,
                """
                INSERT OR IGNORE INTO document_templates
                    (id, code, name, category, paper_size, orientation, body_html, is_active, version,
                     created_at_utc_unix_ms, updated_at_utc_unix_ms)
                VALUES (
                    '11111111-1111-1111-1111-111111111105',
                    'promoter-report',
                    'تقرير دفعة المرقي',
                    'Report',
                    'A4',
                    'Landscape',
                    '<h1 class="doc-title">تقرير دفعة المرقي العقاري</h1>
                <p class="doc-subtitle">المرقي: <strong>{{batch.promoter}}</strong> — الفترة: {{batch.period}} — الحالة: {{batch.status}}</p>
                <table class="doc-table">
                <thead><tr><th>#</th><th>الملف</th><th>الزبون</th><th>المبلغ المعتمد (دج)</th></tr></thead>
                <tbody>
                {{#each lines}}
                <tr><td>{{index}}</td><td>{{file}}</td><td>{{client}}</td><td class="num">{{amount}}</td></tr>
                {{/each}}
                </tbody>
                </table>
                <p class="doc-totals">إجمالي الدفعة: <strong>{{batch.total}}</strong> دج</p>
                <table class="doc-table doc-amounts">
                <tbody>
                <tr><th>رقم الشيك</th><td>{{cheque.number}}</td></tr>
                <tr><th>تاريخ الشيك</th><td>{{cheque.date}}</td></tr>
                <tr><th>حالة الشيك</th><td>{{cheque.status}}</td></tr>
                </tbody>
                </table>',
                    1,
                    1,
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000,
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000
                );
                """,
                """
                INSERT OR IGNORE INTO document_templates
                    (id, code, name, category, paper_size, orientation, body_html, is_active, version,
                     created_at_utc_unix_ms, updated_at_utc_unix_ms)
                VALUES (
                    '11111111-1111-1111-1111-111111111106',
                    'deposit-notice',
                    'إشعار وديعة خزينة',
                    'Notice',
                    'A4',
                    'Portrait',
                    '<h1 class="doc-title">إشعار وديعة خزينة</h1>
                <table class="doc-table doc-amounts">
                <tbody>
                <tr><th>مرجع الوديعة</th><td>{{deposit.reference}}</td></tr>
                <tr><th>الملف</th><td>{{deposit.file}}</td></tr>
                <tr><th>المودع</th><td>{{deposit.depositor}}</td></tr>
                <tr><th>المبلغ الأصلي (دج)</th><td class="num">{{deposit.original}}</td></tr>
                <tr><th>الضريبة الموثّقة (دج)</th><td class="num">{{deposit.tax}}</td></tr>
                <tr><th>المبلغ الصافي (دج)</th><td class="num">{{deposit.net}}</td></tr>
                <tr><th>الحالة</th><td>{{deposit.status}}</td></tr>
                </tbody>
                </table>
                <p class="doc-note">أُعدّ هذا الإشعار آلياً بتاريخ {{generatedOn}} ولا يُعدّ وصلاً بنكياً.</p>',
                    1,
                    1,
                CAST(strftime('%s', 'now') AS INTEGER) * 1000,
                CAST(strftime('%s', 'now') AS INTEGER) * 1000
                );
                """,
            ]),
        new(
            20,
            "20261205_0019_attachments",
            [
                """
                CREATE TABLE IF NOT EXISTS attachments (
                    id TEXT NOT NULL PRIMARY KEY,
                    linked_type TEXT NOT NULL CHECK (linked_type IN ('party', 'file', 'movement', 'loan_cheque', 'deposit', 'promoter_batch', 'promoter_cheque', 'document')),
                    linked_id TEXT NOT NULL CHECK (length(trim(linked_id)) > 0),
                    file_name TEXT NOT NULL CHECK (length(trim(file_name)) > 0),
                    content_type TEXT NOT NULL CHECK (length(trim(content_type)) > 0),
                    size_bytes INTEGER NOT NULL CHECK (size_bytes > 0 AND size_bytes <= 26214400),
                    sha256 TEXT NOT NULL CHECK (length(sha256) = 64),
                    content BLOB NOT NULL,
                    created_at_utc_unix_ms INTEGER NOT NULL CHECK (created_at_utc_unix_ms > 0)
                );
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_attachments_linked
                    ON attachments(linked_type, linked_id);
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_attachments_immutable
                BEFORE UPDATE ON attachments
                WHEN OLD.id <> NEW.id OR OLD.linked_type <> NEW.linked_type
                    OR OLD.linked_id <> NEW.linked_id OR OLD.sha256 <> NEW.sha256
                    OR OLD.content <> NEW.content
                BEGIN
                    SELECT RAISE(ABORT, 'Attachment identity, link and content are immutable.');
                END;
                """,
            ]),
        new(
            21,
            "20261206_0020_regulated_document_engine_v21",
            [
                """
                CREATE TABLE IF NOT EXISTS document_template_versions (
                    id TEXT NOT NULL PRIMARY KEY,
                    template_id TEXT NOT NULL,
                    version_number INTEGER NOT NULL CHECK (version_number > 0),
                    status TEXT NOT NULL CHECK (status IN ('Draft', 'Approved', 'Retired')),
                    document_type TEXT NOT NULL CHECK (document_type IN ('client-statement', 'file-statement', 'treasury-statement', 'balance-letter', 'promoter-report', 'deposit-notice')),
                    title TEXT NOT NULL CHECK (length(trim(title)) > 0),
                    paper_size TEXT NOT NULL CHECK (paper_size IN ('A4', 'A5')),
                    orientation TEXT NOT NULL CHECK (orientation IN ('Portrait', 'Landscape')),
                    components_json TEXT NOT NULL CHECK (length(trim(components_json)) > 2),
                    notes TEXT NULL,
                    created_at_utc_unix_ms INTEGER NOT NULL CHECK (created_at_utc_unix_ms > 0),
                    approved_at_utc_unix_ms INTEGER NULL,
                    FOREIGN KEY (template_id) REFERENCES document_templates(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_document_template_versions_template_ver
                    ON document_template_versions(template_id, version_number);
                """,
                """
                CREATE TABLE IF NOT EXISTS issued_documents (
                    id TEXT NOT NULL PRIMARY KEY,
                    document_number TEXT NOT NULL UNIQUE CHECK (length(trim(document_number)) > 0),
                    document_type TEXT NOT NULL CHECK (document_type IN ('client-statement', 'file-statement', 'treasury-statement', 'balance-letter', 'promoter-report', 'deposit-notice')),
                    template_id TEXT NOT NULL,
                    template_version_id TEXT NOT NULL,
                    source_entity_type TEXT NOT NULL,
                    source_entity_id TEXT NOT NULL,
                    account_code TEXT NULL,
                    idempotency_key TEXT NULL,
                    pdf_bytes BLOB NOT NULL,
                    size_bytes INTEGER NOT NULL CHECK (size_bytes > 0),
                    sha256 TEXT NOT NULL CHECK (length(sha256) = 64),
                    data_snapshot_json TEXT NOT NULL,
                    status TEXT NOT NULL CHECK (status IN ('Issued', 'Superseded')),
                    revises_document_id TEXT NULL,
                    revision_reason TEXT NULL CHECK (revises_document_id IS NULL OR COALESCE(length(trim(revision_reason)), 0) >= 3),
                    issued_at_utc_unix_ms INTEGER NOT NULL CHECK (issued_at_utc_unix_ms > 0),
                    FOREIGN KEY (template_id) REFERENCES document_templates(id) ON DELETE RESTRICT,
                    FOREIGN KEY (template_version_id) REFERENCES document_template_versions(id) ON DELETE RESTRICT,
                    FOREIGN KEY (revises_document_id) REFERENCES issued_documents(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_issued_documents_number
                    ON issued_documents(document_number);
                """,
                """
                CREATE UNIQUE INDEX IF NOT EXISTS UX_issued_documents_idempotency_key
                    ON issued_documents(idempotency_key)
                    WHERE idempotency_key IS NOT NULL;
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_issued_documents_type_issued_at
                    ON issued_documents(document_type, issued_at_utc_unix_ms);
                """,
                """
                CREATE TABLE IF NOT EXISTS document_events (
                    id TEXT NOT NULL PRIMARY KEY,
                    issued_document_id TEXT NULL,
                    template_version_id TEXT NULL,
                    event_type TEXT NOT NULL CHECK (length(trim(event_type)) > 0),
                    detail TEXT NULL,
                    occurred_at_utc_unix_ms INTEGER NOT NULL CHECK (occurred_at_utc_unix_ms > 0),
                    FOREIGN KEY (issued_document_id) REFERENCES issued_documents(id) ON DELETE RESTRICT,
                    FOREIGN KEY (template_version_id) REFERENCES document_template_versions(id) ON DELETE RESTRICT
                );
                """,
                """
                CREATE INDEX IF NOT EXISTS IX_document_events_issued_doc
                    ON document_events(issued_document_id, occurred_at_utc_unix_ms);
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_document_events_no_update
                BEFORE UPDATE ON document_events
                BEGIN
                    SELECT RAISE(ABORT, 'Document audit events are append-only and cannot be updated.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_document_events_no_delete
                BEFORE DELETE ON document_events
                BEGIN
                    SELECT RAISE(ABORT, 'Document audit events are append-only and cannot be deleted.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_issued_documents_no_delete
                BEFORE DELETE ON issued_documents
                BEGIN
                    SELECT RAISE(ABORT, 'Issued official documents are permanently archived and cannot be deleted.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_issued_documents_immutable_except_supersede
                BEFORE UPDATE ON issued_documents
                WHEN NOT (
                    OLD.status = 'Issued'
                    AND NEW.status = 'Superseded'
                    AND NEW.id = OLD.id
                    AND NEW.document_number = OLD.document_number
                    AND NEW.document_type = OLD.document_type
                    AND NEW.template_id = OLD.template_id
                    AND NEW.template_version_id = OLD.template_version_id
                    AND NEW.source_entity_type = OLD.source_entity_type
                    AND NEW.source_entity_id = OLD.source_entity_id
                    AND NEW.account_code IS OLD.account_code
                    AND NEW.idempotency_key IS OLD.idempotency_key
                    AND NEW.pdf_bytes = OLD.pdf_bytes
                    AND NEW.size_bytes = OLD.size_bytes
                    AND NEW.sha256 = OLD.sha256
                    AND NEW.data_snapshot_json = OLD.data_snapshot_json
                    AND NEW.revises_document_id IS OLD.revises_document_id
                    AND NEW.revision_reason IS OLD.revision_reason
                    AND NEW.issued_at_utc_unix_ms = OLD.issued_at_utc_unix_ms
                )
                BEGIN
                    SELECT RAISE(ABORT, 'Issued official documents are immutable; only status transition from Issued to Superseded is permitted.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_document_template_versions_approved_immutable
                BEFORE UPDATE ON document_template_versions
                WHEN OLD.status = 'Approved'
                AND NOT (
                    NEW.status = 'Retired'
                    AND NEW.id = OLD.id
                    AND NEW.template_id = OLD.template_id
                    AND NEW.version_number = OLD.version_number
                    AND NEW.document_type = OLD.document_type
                    AND NEW.title = OLD.title
                    AND NEW.paper_size = OLD.paper_size
                    AND NEW.orientation = OLD.orientation
                    AND NEW.components_json = OLD.components_json
                    AND NEW.notes IS OLD.notes
                    AND NEW.created_at_utc_unix_ms = OLD.created_at_utc_unix_ms
                    AND NEW.approved_at_utc_unix_ms IS OLD.approved_at_utc_unix_ms
                )
                BEGIN
                    SELECT RAISE(ABORT, 'Approved template versions are immutable.');
                END;
                """,
                """
                CREATE TRIGGER IF NOT EXISTS TR_document_template_versions_no_delete
                BEFORE DELETE ON document_template_versions
                WHEN OLD.status <> 'Draft'
                BEGIN
                    SELECT RAISE(ABORT, 'Approved or retired template versions cannot be deleted.');
                END;
                """,
                """
                INSERT OR IGNORE INTO document_template_versions
                    (id, template_id, version_number, status, document_type, title, paper_size, orientation, components_json, notes, created_at_utc_unix_ms, approved_at_utc_unix_ms)
                SELECT
                    '22222222-2222-4222-8222-222222222201',
                    '11111111-1111-1111-1111-111111111101',
                    1,
                    'Approved',
                    'client-statement',
                    'كشف حساب زبون — النسخة المعتمدة',
                    'A4',
                    'Portrait',
                    '[{"kind":"Header","title":"كشف حساب زبون","subtitle":"الزبون: {{party.name}} ({{party.type}})","showOfficeMeta":true,"showIssueMeta":true},{"kind":"Field","label":"اسم الزبون","fieldKey":"party.name"},{"kind":"Field","label":"إجمالي التخصيصات (دج)","fieldKey":"totals.allocations"},{"kind":"Field","label":"إجمالي الدفعات (دج)","fieldKey":"totals.payments"},{"kind":"Field","label":"الرصيد المستحق (دج)","fieldKey":"totals.balance"},{"kind":"Table","title":"سجل القيود المحاسبية للزبون","datasetKey":"entries","columns":[{"header":"#","fieldKey":"index","isNumeric":true},{"header":"التاريخ","fieldKey":"date","isNumeric":true},{"header":"النوع","fieldKey":"type","isNumeric":false},{"header":"المبلغ (دج)","fieldKey":"amount","isNumeric":true},{"header":"المرجع","fieldKey":"reference","isNumeric":false},{"header":"الملف","fieldKey":"file","isNumeric":false}]},{"kind":"Footer","text":"صدر هذا الكشف آلياً من النظام المعتمد بتاريخ {{generatedOn}}."}]',
                    'نسخة مهيّأة أولياً للمخطط v21',
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000,
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000
                WHERE EXISTS (SELECT 1 FROM document_templates WHERE id = '11111111-1111-1111-1111-111111111101');
                """,
                """
                INSERT OR IGNORE INTO document_template_versions
                    (id, template_id, version_number, status, document_type, title, paper_size, orientation, components_json, notes, created_at_utc_unix_ms, approved_at_utc_unix_ms)
                SELECT
                    '22222222-2222-4222-8222-222222222202',
                    '11111111-1111-1111-1111-111111111102',
                    1,
                    'Approved',
                    'file-statement',
                    'كشف حساب ملف توثيق — النسخة المعتمدة',
                    'A4',
                    'Portrait',
                    '[{"kind":"Header","title":"كشف حساب ملف توثيق","subtitle":"الملف: {{file.reference}} — {{file.title}}","showOfficeMeta":true,"showIssueMeta":true},{"kind":"Field","label":"مرجع الملف","fieldKey":"file.reference"},{"kind":"Field","label":"تاريخ الفتح","fieldKey":"file.openedOn"},{"kind":"Field","label":"حالة الملف","fieldKey":"file.status"},{"kind":"Field","label":"الرصيد المستحق (دج)","fieldKey":"totals.balance"},{"kind":"Table","title":"العمليات المسجّلة على الملف","datasetKey":"entries","columns":[{"header":"#","fieldKey":"index","isNumeric":true},{"header":"التاريخ","fieldKey":"date","isNumeric":true},{"header":"الزبون","fieldKey":"party","isNumeric":false},{"header":"النوع","fieldKey":"type","isNumeric":false},{"header":"المبلغ (دج)","fieldKey":"amount","isNumeric":true},{"header":"المرجع","fieldKey":"reference","isNumeric":false}]},{"kind":"Footer","text":"إجمالي التخصيصات: {{totals.allocations}} دج — إجمالي الدفعات: {{totals.payments}} دج — الرصيد: {{totals.balance}} دج"}]',
                    'نسخة مهيّأة أولياً للمخطط v21',
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000,
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000
                WHERE EXISTS (SELECT 1 FROM document_templates WHERE id = '11111111-1111-1111-1111-111111111102');
                """,
                """
                INSERT OR IGNORE INTO document_template_versions
                    (id, template_id, version_number, status, document_type, title, paper_size, orientation, components_json, notes, created_at_utc_unix_ms, approved_at_utc_unix_ms)
                SELECT
                    '22222222-2222-4222-8222-222222222203',
                    '11111111-1111-1111-1111-111111111103',
                    1,
                    'Approved',
                    'treasury-statement',
                    'كشف حساب الخزينة — النسخة المعتمدة',
                    'A4',
                    'Landscape',
                    '[{"kind":"Header","title":"كشف حساب الخزينة — {{account.label}}","subtitle":"الرصيد المرحّل الحالي: {{account.balance}} دج","showOfficeMeta":true,"showIssueMeta":true},{"kind":"Field","label":"رمز الحساب","fieldKey":"account.code"},{"kind":"Field","label":"الرصيد المرحّل (دج)","fieldKey":"account.balance"},{"kind":"Table","title":"سجل القيود المرحّلة","datasetKey":"entries","columns":[{"header":"#","fieldKey":"index","isNumeric":true},{"header":"التاريخ","fieldKey":"date","isNumeric":true},{"header":"الاتجاه","fieldKey":"direction","isNumeric":false},{"header":"المبلغ (دج)","fieldKey":"amount","isNumeric":true},{"header":"الرصيد الجاري (دج)","fieldKey":"balance","isNumeric":true},{"header":"وسيلة الدفع","fieldKey":"paymentMethod","isNumeric":false},{"header":"المرجع","fieldKey":"reference","isNumeric":false},{"header":"الإثبات","fieldKey":"evidence","isNumeric":false}]},{"kind":"Footer","text":"يعرض هذا الكشف القيود المرحّلة فقط ضمن حساب {{account.code}} المستقل."}]',
                    'نسخة مهيّأة أولياً للمخطط v21',
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000,
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000
                WHERE EXISTS (SELECT 1 FROM document_templates WHERE id = '11111111-1111-1111-1111-111111111103');
                """,
                """
                INSERT OR IGNORE INTO document_template_versions
                    (id, template_id, version_number, status, document_type, title, paper_size, orientation, components_json, notes, created_at_utc_unix_ms, approved_at_utc_unix_ms)
                SELECT
                    '22222222-2222-4222-8222-222222222204',
                    '11111111-1111-1111-1111-111111111104',
                    1,
                    'Approved',
                    'balance-letter',
                    'خطاب تأكيد رصيد — النسخة المعتمدة',
                    'A4',
                    'Portrait',
                    '[{"kind":"Header","title":"خطاب تأكيد رصيد","subtitle":"مكتب التوثيق — ولاية {{office.wilaya}}","showOfficeMeta":true,"showIssueMeta":true},{"kind":"Paragraph","text":"نشهد نحن {{office.notary}}، الموثّق ب{{office.wilaya}}، أن السيد(ة) {{party.name}} لديه(لها) لدى حسابات مكتبنا الرصيد المفصّل أدناه حتى تاريخ {{generatedOn}}."},{"kind":"Field","label":"إجمالي التخصيصات (دج)","fieldKey":"totals.allocations"},{"kind":"Field","label":"إجمالي الدفعات (دج)","fieldKey":"totals.payments"},{"kind":"Field","label":"تصحيحات عكسية (دج)","fieldKey":"totals.corrections"},{"kind":"Field","label":"الرصيد المستحق (دج)","fieldKey":"totals.balance"},{"kind":"SignatureBlock","rightLabel":"الموثّق وختم المكتب","leftLabel":"تأشيرة المعني","showNotaryName":true},{"kind":"Footer","text":"حُرّر هذا الخطاب بناءً على طلب المعني بتاريخ {{generatedOn}} للاستعمال الرسمي."}]',
                    'نسخة مهيّأة أولياً للمخطط v21',
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000,
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000
                WHERE EXISTS (SELECT 1 FROM document_templates WHERE id = '11111111-1111-1111-1111-111111111104');
                """,
                """
                INSERT OR IGNORE INTO document_template_versions
                    (id, template_id, version_number, status, document_type, title, paper_size, orientation, components_json, notes, created_at_utc_unix_ms, approved_at_utc_unix_ms)
                SELECT
                    '22222222-2222-4222-8222-222222222205',
                    '11111111-1111-1111-1111-111111111105',
                    1,
                    'Approved',
                    'promoter-report',
                    'تقرير دفعة المرقي العقاري — النسخة المعتمدة',
                    'A4',
                    'Portrait',
                    '[{"kind":"Header","title":"تقرير دفعة المرقي العقاري","subtitle":"المرقي: {{batch.promoter}} — الفترة: {{batch.period}}","showOfficeMeta":true,"showIssueMeta":true},{"kind":"Field","label":"حالة الدفعة","fieldKey":"batch.status"},{"kind":"Field","label":"الإجمالي المعتمد للدفعة (دج)","fieldKey":"batch.total"},{"kind":"Field","label":"رقم الشيك","fieldKey":"cheque.number"},{"kind":"Field","label":"تاريخ الشيك","fieldKey":"cheque.date"},{"kind":"Field","label":"حالة الشيك","fieldKey":"cheque.status"},{"kind":"Table","title":"البنود المعتمدة ضمن الدفعة","datasetKey":"lines","columns":[{"header":"#","fieldKey":"index","isNumeric":true},{"header":"الملف","fieldKey":"file","isNumeric":false},{"header":"الزبون","fieldKey":"client","isNumeric":false},{"header":"المصدر","fieldKey":"source","isNumeric":false},{"header":"التاريخ","fieldKey":"date","isNumeric":true},{"header":"المبلغ المعتمد (دج)","fieldKey":"amount","isNumeric":true}]},{"kind":"SignatureBlock","rightLabel":"الموثّق وختم المكتب","leftLabel":"توقيع المرقي المستفيد","showNotaryName":true},{"kind":"Footer","text":"الإجمالي المعتمد للدفعة: {{batch.total}} دج — شيك رقم {{cheque.number}}."}]',
                    'نسخة مهيّأة أولياً للمخطط v21',
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000,
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000
                WHERE EXISTS (SELECT 1 FROM document_templates WHERE id = '11111111-1111-1111-1111-111111111105');
                """,
                """
                INSERT OR IGNORE INTO document_template_versions
                    (id, template_id, version_number, status, document_type, title, paper_size, orientation, components_json, notes, created_at_utc_unix_ms, approved_at_utc_unix_ms)
                SELECT
                    '22222222-2222-4222-8222-222222222206',
                    '11111111-1111-1111-1111-111111111106',
                    1,
                    'Approved',
                    'deposit-notice',
                    'إشعار وديعة خزينة — النسخة المعتمدة',
                    'A5',
                    'Portrait',
                    '[{"kind":"Header","title":"إشعار وديعة خزينة","subtitle":"مرجع الوديعة: {{deposit.reference}}","showOfficeMeta":true,"showIssueMeta":true},{"kind":"Field","label":"مرجع الوديعة","fieldKey":"deposit.reference"},{"kind":"Field","label":"ملف التوثيق","fieldKey":"deposit.file"},{"kind":"Field","label":"المودع","fieldKey":"deposit.depositor"},{"kind":"Field","label":"المبلغ الأصلي (دج)","fieldKey":"deposit.original"},{"kind":"Field","label":"الضريبة الموثّقة (دج)","fieldKey":"deposit.tax"},{"kind":"Field","label":"المبلغ الصافي (دج)","fieldKey":"deposit.net"},{"kind":"Field","label":"حالة الوديعة","fieldKey":"deposit.status"},{"kind":"SignatureBlock","rightLabel":"الموثّق وختم المكتب","leftLabel":"تأشيرة المودع","showNotaryName":true},{"kind":"Footer","text":"أُعدّ هذا الإشعار رسمياً بتاريخ {{generatedOn}} في حدود الصلاحيات القانونية للمكتب."}]',
                    'نسخة مهيّأة أولياً للمخطط v21',
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000,
                    CAST(strftime('%s', 'now') AS INTEGER) * 1000
                WHERE EXISTS (SELECT 1 FROM document_templates WHERE id = '11111111-1111-1111-1111-111111111106');
                """
            ]),
    ];

    // Use the very same migration definitions when validating critical
    // triggers on a restored staging database; never duplicate their SQL.
    internal static string GetRequiredTriggerSql(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var prefix = $"CREATE TRIGGER IF NOT EXISTS {name}";
        var matches = Migrations.SelectMany(migration => migration.Commands)
            .Where(sql => sql.StartsWith(prefix, StringComparison.Ordinal)
                && sql.Length > prefix.Length && char.IsWhiteSpace(sql[prefix.Length]))
            .ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException("A required trigger does not have exactly one migration definition.");
        return matches[0];
    }

    public static void ApplyPending(
        SqliteConnection connection,
        int currentVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        foreach (var migration in Migrations.Where(item => item.Version > currentVersion))
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var transaction = connection.BeginTransaction();
            foreach (var sql in migration.Commands)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (IsAlreadyAppliedAddColumn(sql, connection, transaction))
                    continue;

                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }

            using (var historyCommand = connection.CreateCommand())
            {
                historyCommand.Transaction = transaction;
                historyCommand.CommandText = """
                    INSERT INTO schema_migrations (version, migration_id, applied_at_utc_unix_ms)
                    VALUES ($version, $migrationId, $appliedAt);
                    """;
                historyCommand.Parameters.AddWithValue("$version", migration.Version);
                historyCommand.Parameters.AddWithValue("$migrationId", migration.Id);
                historyCommand.Parameters.AddWithValue(
                    "$appliedAt",
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                historyCommand.ExecuteNonQuery();
            }

            using (var versionCommand = connection.CreateCommand())
            {
                versionCommand.Transaction = transaction;
                versionCommand.CommandText = $"PRAGMA user_version = {migration.Version};";
                versionCommand.ExecuteNonQuery();
            }

            transaction.Commit();
            currentVersion = migration.Version;
        }
    }

    /// <summary>
    /// The baseline for a brand-new database is created by EF <c>EnsureCreated</c>
    /// from the CURRENT model, so columns introduced by later <c>ALTER TABLE … ADD
    /// COLUMN</c> migrations (e.g. v15 source_ledger_entry_id, v18 payment_method)
    /// may already exist. Those statements are skipped so migration replay stays
    /// idempotent; every other command runs unchanged.
    /// </summary>
    private static bool IsAlreadyAppliedAddColumn(
        string sql,
        SqliteConnection connection,
        SqliteTransaction transaction)
    {
        var tokens = sql.TrimStart()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length < 6
            || !tokens[0].Equals("ALTER", StringComparison.OrdinalIgnoreCase)
            || !tokens[1].Equals("TABLE", StringComparison.OrdinalIgnoreCase)
            || !tokens[3].Equals("ADD", StringComparison.OrdinalIgnoreCase)
            || !tokens[4].Equals("COLUMN", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var tableName = tokens[2].Trim('"', '[', ']');
        var columnName = tokens[5].TrimEnd(';', '"', '[', ']');
        return ColumnExists(connection, transaction, tableName, columnName);
    }

    private static bool ColumnExists(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string tableName,
        string columnName)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"PRAGMA table_info({tableName});";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}

public sealed record EncryptedDatabaseBackupInfo(
    string FilePath,
    long SizeBytes,
    string Sha256,
    DateTimeOffset CreatedAtUtc);
