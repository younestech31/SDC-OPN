using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Infrastructure.Clock;
using NotaryPro.Infrastructure.Persistence;
using NotaryPro.Web.Contracts;
using NotaryPro.Web.Hosting;

namespace NotaryPro.Web.Services;

public sealed record UnlockedWorkspaceRuntime(
    SqliteOfficeDatabase Database,
    IClock Clock,
    IOfficeWorkspaceService Workspace,
    IOfficePartyService LegacyParties,
    IOpnLedgerRepository OpnLedgerRepository,
    ISdcLedgerRepository SdcLedgerRepository,
    IOpnLedgerService OpnLedger,
    ISdcLedgerService SdcLedger,
    ITreasuryReconciliationRepository ReconciliationRepository,
    ITreasuryReconciliationService Reconciliation,
    ISdcClientSubledgerRepository ClientSubledgerRepository,
    ISdcClientSubledgerService ClientSubledger,
    IPartyFileRoleService PartyFileRoles,
    IIncomingLoanChequeService IncomingLoanCheques,
    IOfficeDepositService OfficeDeposits,
    ITaxVerificationService TaxVerifications,
    IDepositSettlementRepository DepositSettlementRepository,
    IDepositSettlementService DepositSettlements,
    IPromoterPaymentEligibilityService PromoterEligibility,
    IPromoterPaymentBatchService PromoterBatches,
    IPromoterPaymentChequeService PromoterCheques,
    IOfficeProfileRepository OfficeProfiles,
    IAuditLogRepository AuditLog,
    INotificationRepository Notifications,
    IDocumentTemplateRepository DocumentTemplates,
    IDocumentArchiveRepository DocumentArchive,
    IAttachmentRepository Attachments);

public sealed class WorkspaceVaultManager : IDisposable
{
    // The browser JSON/Base64 restore API accepts at most 64 MiB decoded.
    private const long MaximumApiBackupBytes = 64L * 1024 * 1024;
    public const int MinimumPassphraseLength = 12;

    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly string _databasePath;
    private readonly string _backupsDirectory;
    private readonly IClock _clock;
    private readonly TimeSpan _sessionLifetime;
    private readonly Action<string> _deleteTemporaryUpload;

    private UnlockedWorkspaceRuntime? _activeRuntime;
    private string? _activePassphrase;
    private byte[]? _sessionTokenSha256;
    private DateTimeOffset _sessionExpiresAtUtc;
    private bool _disposed;

    public WorkspaceVaultManager(
        string databasePath,
        string backupsDirectory,
        IClock? clock = null,
        TimeSpan? sessionLifetime = null)
        : this(databasePath, backupsDirectory, clock, File.Delete, sessionLifetime)
    {
    }

    // Internal file-operation seam for deterministic cleanup-failure tests.
    internal WorkspaceVaultManager(
        string databasePath,
        string backupsDirectory,
        IClock? clock,
        Action<string> deleteTemporaryUpload,
        TimeSpan? sessionLifetime = null)
    {
        ArgumentNullException.ThrowIfNull(deleteTemporaryUpload);
        _deleteTemporaryUpload = deleteTemporaryUpload;
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(backupsDirectory);

        _ = SqlCipherRuntimeGuard.VerifyProvider();

        _databasePath = Path.GetFullPath(databasePath);
        _backupsDirectory = Path.GetFullPath(backupsDirectory);
        _clock = clock ?? new SystemClock();
        _sessionLifetime = sessionLifetime ?? SessionLifetimeConfiguration.Default;

        var dbDir = Path.GetDirectoryName(_databasePath);
        if (!string.IsNullOrWhiteSpace(dbDir))
            Directory.CreateDirectory(dbDir);
        Directory.CreateDirectory(_backupsDirectory);
    }

    public string DatabasePath => _databasePath;
    public string BackupsDirectory => _backupsDirectory;

    public AuthStatusResponse GetAuthStatus()
    {
        var databaseExists = File.Exists(_databasePath) && new FileInfo(_databasePath).Length > 0;
        var isUnlocked = _activeRuntime is not null && _sessionTokenSha256 is not null && _clock.UtcNow < _sessionExpiresAtUtc;
        return new AuthStatusResponse(databaseExists, isUnlocked);
    }

    public bool ValidateSessionToken(string? bearerToken)
    {
        if (string.IsNullOrWhiteSpace(bearerToken))
            return false;

        var expectedHash = _sessionTokenSha256;
        var runtime = _activeRuntime;
        var expiresAt = _sessionExpiresAtUtc;
        if (runtime is null || expectedHash is null || _clock.UtcNow >= expiresAt)
            return false;

        var actualHash = SHA256.HashData(Encoding.UTF8.GetBytes(bearerToken.Trim()));
        if (!CryptographicOperations.FixedTimeEquals(expectedHash, actualHash))
            return false;

        _sessionExpiresAtUtc = _clock.UtcNow.Add(_sessionLifetime);
        return true;
    }

    /// <summary>Validate the current session while serialized with lifecycle changes.</summary>
    public async Task<bool> ValidateSessionTokenAsync(string? bearerToken, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _lifecycleGate.WaitAsync(cancellationToken);
        try { return ValidateSessionToken(bearerToken); }
        finally { _lifecycleGate.Release(); }
    }

    // The legacy tuple-returning method is useful to internal callers that
    // own the vault lifetime; HTTP response work must instead use the gated callback.
    internal Task<(string Token, UnlockedWorkspaceRuntime Runtime)> InitOrUnlockAsync(
        string? rawPassphrase,
        bool requireNewDatabase,
        CancellationToken cancellationToken = default) =>
        InitOrUnlockWithResponseAsync(rawPassphrase, requireNewDatabase,
            (token, runtime, _) => Task.FromResult((token, runtime)), cancellationToken);

    /// <summary>
    /// Build a lifecycle response before another lifecycle operation can replace
    /// or dispose this runtime. The callback must not re-enter the vault gate.
    /// </summary>
    public async Task<T> InitOrUnlockWithResponseAsync<T>(
        string? rawPassphrase,
        bool requireNewDatabase,
        Func<string, UnlockedWorkspaceRuntime, CancellationToken, Task<T>> buildResponse,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(buildResponse);
        var passphrase = ValidatePassphrase(rawPassphrase);

        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            var exists = File.Exists(_databasePath) && new FileInfo(_databasePath).Length > 0;
            if (requireNewDatabase && exists)
                throw new InvalidOperationException("قاعدة البيانات موجودة بالفعل؛ استخدم فتح القاعدة بدلاً من إنشاء قاعدة جديدة.");

            var candidateDb = new SqliteOfficeDatabase(_databasePath, passphrase);
            try
            {
                await candidateDb.InitializeAsync(cancellationToken);
            }
            catch
            {
                candidateDb.Dispose();
                throw;
            }

            var previous = _activeRuntime;
            _activeRuntime = BuildRuntime(candidateDb, _clock);
            _activePassphrase = passphrase;
            previous?.Database.Dispose();

            var token = IssueNewSessionToken();
            return await buildResponse(token, _activeRuntime, cancellationToken);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task LockAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            ClearActiveSessionUnsafe();
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <summary>
    /// Authenticates and locks under the same lifecycle gate so a request with
    /// an old token cannot lock a newly opened session while waiting.
    /// </summary>
    public async Task LockWithSessionAsync(string? bearerToken, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            if (!ValidateSessionToken(bearerToken))
                throw new UnauthorizedAccessException("The current session is required to lock the workspace.");

            await AuditLogRecorder.TryAppendAsync(
                _activeRuntime!, "auth.lock", "إقفال القاعدة المشفرة", cancellationToken: cancellationToken);
            ClearActiveSessionUnsafe();
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    internal async Task<T> ExecuteWithRuntimeAsync<T>(
        Func<UnlockedWorkspaceRuntime, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(operation);

        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            var runtime = _activeRuntime
                ?? throw new UnauthorizedAccessException("قاعدة البيانات المشفرة مقفلة حالياً؛ يرجى فتحها بعبارة المرور.");
            return await operation(runtime, cancellationToken);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <summary>
    /// Revalidates a request's token after acquiring the lifecycle gate. A
    /// session that expired or was replaced while waiting cannot use the new runtime.
    /// </summary>
    public async Task<T> ExecuteWithSessionAsync<T>(
        string? bearerToken,
        Func<UnlockedWorkspaceRuntime, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(operation);
        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            if (!ValidateSessionToken(bearerToken))
                throw new UnauthorizedAccessException("The current session is required for this workspace operation.");
            return await operation(_activeRuntime!, cancellationToken);
        }
        finally { _lifecycleGate.Release(); }
    }

    internal Task<BackupExportResponse> ExportBackupAsync(CancellationToken cancellationToken = default) =>
        ExecuteWithRuntimeAsync(ExportBackupCoreAsync, cancellationToken);

    public Task<BackupExportResponse> ExportBackupWithSessionAsync(
        string? bearerToken, CancellationToken cancellationToken = default) =>
        ExecuteWithSessionAsync(bearerToken, ExportBackupCoreAsync, cancellationToken);

    /// <summary>
    /// Creates an immutable encrypted snapshot for a streamed HTTP download.
    /// The session and lifecycle gate are held until the file is fully created
    /// and hashed; the resulting file no longer depends on the live database.
    /// </summary>
    public Task<EncryptedDatabaseBackupInfo> ExportBackupFileWithSessionAsync(
        string? bearerToken, CancellationToken cancellationToken = default) =>
        ExecuteWithSessionAsync(bearerToken, ExportBackupFileCoreAsync, cancellationToken);

    private async Task<BackupExportResponse> ExportBackupCoreAsync(
        UnlockedWorkspaceRuntime runtime, CancellationToken cancellationToken)
    {
        var info = await ExportBackupFileCoreAsync(runtime, cancellationToken);
        var bytes = await File.ReadAllBytesAsync(info.FilePath, cancellationToken);
        return new BackupExportResponse(
            FileName: Path.GetFileName(info.FilePath),
            SizeBytes: info.SizeBytes,
            Sha256: info.Sha256.ToLowerInvariant(),
            CreatedAtUtc: info.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture),
            Base64Content: Convert.ToBase64String(bytes));
    }

    private async Task<EncryptedDatabaseBackupInfo> ExportBackupFileCoreAsync(
        UnlockedWorkspaceRuntime runtime, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_backupsDirectory);
        var timestamp = _clock.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var fileName = $"comptaopn-{timestamp}.db.enc";
        var fullPath = Path.Combine(_backupsDirectory, fileName);
        return await runtime.Database.CreateEncryptedBackupAsync(
            fullPath, cancellationToken, MaximumApiBackupBytes);
    }

    internal Task<(string Token, BackupRestoreInfoDto RestoreInfo, UnlockedWorkspaceRuntime Runtime)> RestoreFromBase64Async(
        string? rawPassphrase,
        string? fileBase64,
        CancellationToken cancellationToken = default) =>
        RestoreWithResponseAsync(rawPassphrase, fileBase64,
            (token, info, runtime, _) => Task.FromResult((token, info, runtime)), cancellationToken);

    /// <summary>Build the restore response under the lifecycle gate; do not re-enter it in the callback.</summary>
    public async Task<T> RestoreWithResponseAsync<T>(
        string? rawPassphrase,
        string? fileBase64,
        Func<string, BackupRestoreInfoDto, UnlockedWorkspaceRuntime, CancellationToken, Task<T>> buildResponse,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(buildResponse);
        var passphrase = ValidatePassphrase(rawPassphrase);
        if (string.IsNullOrWhiteSpace(fileBase64))
            throw new ArgumentException("ملف النسخة الاحتياطية مطلوب للاسترجاع.");

        byte[] backupBytes;
        try
        {
            backupBytes = Convert.FromBase64String(fileBase64.Trim());
        }
        catch (FormatException ex)
        {
            throw new ArgumentException("ترميز ملف النسخة الاحتياطية (Base64) غير صالح.", ex);
        }

        if (backupBytes.Length < 4096)
            throw new ArgumentException("ملف النسخة الاحتياطية صغير جداً أو تالف.");
        if (backupBytes.Length > 64 * 1024 * 1024)
            throw new ArgumentException("حجم ملف النسخة الاحتياطية يتجاوز الحد المسموح به (64 ميغابايت).");

        await _lifecycleGate.WaitAsync(cancellationToken);
        var tempUploadPath = Path.Combine(
            Path.GetTempPath(),
            $"comptaopn-upload-{Guid.NewGuid():N}.db.enc");
        try
        {
            await File.WriteAllBytesAsync(tempUploadPath, backupBytes, cancellationToken);

            // 1. Authenticate & integrity-check the uploaded SQLCipher backup before touching the live DB.
            using (var checkConn = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabaseReadOnly(tempUploadPath, passphrase))
            {
                using var cmd = checkConn.CreateCommand();
                cmd.CommandText = "PRAGMA integrity_check;";
                var integrity = Convert.ToString(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("فشل فحص سلامة النسخة الاحتياطية (integrity_check).");
            }

            // 2. Cleanly checkpoint and close any active database & pooled connections so WAL sidecars are flushed.
            // Query connections never outlive their scope, but the runtime is
            // still disposed first so no new scope can start while the database
            // file is replaced.
            var previousPassphrase = _activePassphrase;
            _activeRuntime?.Database.Dispose();
            _activeRuntime = null;
            SqliteConnection.ClearAllPools();

            // Authenticate and checkpoint the existing database with its own key.
            // Never move it on failure: the lower-level restore stages and validates
            // the backup first, then atomically replaces and archives the destination.
            var currentDbPassphrase = previousPassphrase ?? passphrase;
            if (File.Exists(_databasePath))
            {
                using var existingConn = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(_databasePath, currentDbPassphrase);
                using var ckpt = existingConn.CreateCommand();
                ckpt.CommandText = "PRAGMA wal_checkpoint(TRUNCATE); PRAGMA journal_mode = DELETE;";
                ckpt.ExecuteNonQuery();
            }
            SqliteConnection.ClearAllPools();

            var restoreResult = await SqliteBackupRestoreService.RestoreEncryptedBackupAsync(
                tempUploadPath,
                _databasePath,
                passphrase,
                cancellationToken,
                destinationPassphrase: currentDbPassphrase);

            var restoredDb = new SqliteOfficeDatabase(_databasePath, passphrase);
            await restoredDb.InitializeAsync(cancellationToken);

            _activeRuntime = BuildRuntime(restoredDb, _clock);
            _activePassphrase = passphrase;
            var newToken = IssueNewSessionToken();

            var preservedPath = restoreResult.PreservedPreviousDatabasePath;
            var restoreInfoDto = new BackupRestoreInfoDto(
                PreservedPreviousPath: preservedPath is null ? null : Path.GetFileName(preservedPath),
                SizeBytes: restoreResult.SizeBytes,
                Sha256: restoreResult.Sha256.ToLowerInvariant(),
                RestoredAtUtc: restoreResult.RestoredAtUtc.ToString("O", CultureInfo.InvariantCulture));

            return await buildResponse(newToken, restoreInfoDto, _activeRuntime, cancellationToken);
        }
        finally
        {
            // Deletion errors must remain visible, but must never strand the
            // lifecycle gate (restore may already have committed by now).
            try
            {
                if (File.Exists(tempUploadPath))
                    _deleteTemporaryUpload(tempUploadPath);
            }
            finally
            {
                _lifecycleGate.Release();
            }
        }
    }

    private static string ValidatePassphrase(string? rawPassphrase)
    {
        if (string.IsNullOrWhiteSpace(rawPassphrase))
            throw new ArgumentException($"عبارة المرور مطلوبة ولا تقل عن {MinimumPassphraseLength} محرفاً.");

        var passphrase = rawPassphrase.Trim();
        if (passphrase.Length < MinimumPassphraseLength)
            throw new ArgumentException($"يجب أن تتكون عبارة المرور من {MinimumPassphraseLength} محرفاً على الأقل.");
        if (passphrase.Any(char.IsControl))
            throw new ArgumentException("عبارة المرور لا يجوز أن تحتوي على محارف تحكم غير قابلة للطباعة.");

        return passphrase;
    }

    private string IssueNewSessionToken()
    {
        var randomBytes = RandomNumberGenerator.GetBytes(32);
        var token = Convert.ToHexStringLower(randomBytes);
        _sessionTokenSha256 = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        _sessionExpiresAtUtc = _clock.UtcNow.Add(_sessionLifetime);
        return token;
    }

    private void ClearActiveSessionUnsafe()
    {
        if (_sessionTokenSha256 is not null)
        {
            CryptographicOperations.ZeroMemory(_sessionTokenSha256);
            _sessionTokenSha256 = null;
        }

        _sessionExpiresAtUtc = DateTimeOffset.MinValue;
        _activePassphrase = null;
        _activeRuntime?.Database.Dispose();
        _activeRuntime = null;
        SqliteConnection.ClearAllPools();
    }

    private static UnlockedWorkspaceRuntime BuildRuntime(SqliteOfficeDatabase database, IClock clock)
    {
        var fileRepo = new SqliteOfficeFileRepository(database);
        var movementRepo = new SqliteCashMovementRepository(database);
        var legacyPartyRepo = new SqliteOfficePartyRepository(database);
        var opnRepo = new SqliteOpnLedgerRepository(database);
        var sdcRepo = new SqliteSdcLedgerRepository(database);
        var reconciliationRepo = new SqliteTreasuryReconciliationRepository(database);
        var subledgerRepo = new SqliteSdcClientSubledgerRepository(database);
        var partyFileRoleRepo = new SqlitePartyFileRoleRepository(database);
        var loanChequeRepo = new SqliteIncomingLoanChequeRepository(database);
        var depositRepo = new SqliteOfficeDepositRepository(database);
        var taxRepo = new SqliteTaxVerificationRepository(database);
        var settlementRepo = new SqliteDepositSettlementRepository(database);
        var eligibilityRepo = new SqlitePromoterPaymentEligibilityRepository(database);
        var batchRepo = new SqlitePromoterPaymentBatchRepository(database);
        var promoterChequeRepo = new SqlitePromoterPaymentChequeRepository(database);
        var officeProfileRepo = new SqliteOfficeProfileRepository(database);
        var auditLogRepo = new SqliteAuditLogRepository(database);
        var notificationRepo = new SqliteNotificationRepository(database);
        var documentTemplateRepo = new SqliteDocumentTemplateRepository(database);
        var documentArchiveRepo = new SqliteDocumentArchiveRepository(database);
        var attachmentRepo = new SqliteAttachmentRepository(database);

        var workspace = new OfficeWorkspaceService(fileRepo, movementRepo, clock);
        var legacyParties = new OfficePartyService(fileRepo, legacyPartyRepo, clock);
        var opnLedger = new OpnLedgerService(opnRepo, clock);
        var sdcLedger = new SdcLedgerService(sdcRepo, clock);
        var reconciliation = new TreasuryReconciliationService(reconciliationRepo, clock);
        var clientSubledger = new SdcClientSubledgerService(subledgerRepo, clock);
        var partyFileRoles = new PartyFileRoleService(partyFileRoleRepo, clock);
        var incomingLoanCheques = new IncomingLoanChequeService(loanChequeRepo, clock);
        var officeDeposits = new OfficeDepositService(depositRepo, clock);
        var taxVerifications = new TaxVerificationService(depositRepo, taxRepo, clock);
        var depositSettlements = new DepositSettlementService(depositRepo, taxRepo, settlementRepo, clock);
        var promoterEligibility = new PromoterPaymentEligibilityService(eligibilityRepo);
        var promoterBatches = new PromoterPaymentBatchService(promoterEligibility, batchRepo);
        var promoterCheques = new PromoterPaymentChequeService(promoterBatches, promoterChequeRepo);

        return new UnlockedWorkspaceRuntime(
            database,
            clock,
            workspace,
            legacyParties,
            opnRepo,
            sdcRepo,
            opnLedger,
            sdcLedger,
            reconciliationRepo,
            reconciliation,
            subledgerRepo,
            clientSubledger,
            partyFileRoles,
            incomingLoanCheques,
            officeDeposits,
            taxVerifications,
            settlementRepo,
            depositSettlements,
            promoterEligibility,
            promoterBatches,
            promoterCheques,
            officeProfileRepo,
            auditLogRepo,
            notificationRepo,
            documentTemplateRepo,
            documentArchiveRepo,
            attachmentRepo);
    }

    /// <summary>
    /// Changes the SQLCipher passphrase in place (PRAGMA rekey). When the vault
    /// is unlocked the session token stays valid and the runtime is reopened
    /// with the new passphrase; when locked, only the file key changes.
    /// </summary>
    internal Task RekeyAsync(
        string? rawCurrentPassphrase,
        string? rawNewPassphrase,
        CancellationToken cancellationToken = default) =>
        RekeyCoreAsync(rawCurrentPassphrase, rawNewPassphrase, null, cancellationToken);

    /// <summary>Run active-session post-rekey work under the same gate. Callback must not re-enter the gate.</summary>
    public Task RekeyWithActiveSessionAsync(
        string? rawCurrentPassphrase,
        string? rawNewPassphrase,
        Func<UnlockedWorkspaceRuntime, CancellationToken, Task> onActiveSession,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onActiveSession);
        return RekeyCoreAsync(rawCurrentPassphrase, rawNewPassphrase, onActiveSession, cancellationToken);
    }

    private async Task RekeyCoreAsync(
        string? rawCurrentPassphrase,
        string? rawNewPassphrase,
        Func<UnlockedWorkspaceRuntime, CancellationToken, Task>? onActiveSession,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(rawCurrentPassphrase))
            throw new ArgumentException("عبارة المرور الحالية مطلوبة لإعادة التعيين.");
        var currentPassphrase = rawCurrentPassphrase.Trim();
        var newPassphrase = ValidatePassphrase(rawNewPassphrase);

        if (string.Equals(currentPassphrase, newPassphrase, StringComparison.Ordinal))
            throw new ArgumentException("عبارة المرور الجديدة يجب أن تختلف عن الحالية.");

        var exists = File.Exists(_databasePath) && new FileInfo(_databasePath).Length > 0;
        if (!exists)
            throw new InvalidOperationException("قاعدة البيانات غير موجودة؛ لا يمكن إعادة تعيين عبارة المرور.");

        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            var hadActiveSession = _sessionTokenSha256 is not null
                && _activeRuntime is not null
                && _clock.UtcNow < _sessionExpiresAtUtc;

            // Dispose the live runtime without discarding the session token so
            // an unlocked workspace can be reopened under the new key.
            _activeRuntime?.Database.Dispose();
            _activeRuntime = null;
            SqliteConnection.ClearAllPools();

            cancellationToken.ThrowIfCancellationRequested();
            await Task.Run(() =>
            {
                using var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(
                    _databasePath, currentPassphrase);
                using var command = connection.CreateCommand();
                var escaped = newPassphrase.Replace("'", "''", StringComparison.Ordinal);
                command.CommandText = $"PRAGMA rekey = '{escaped}';";
                command.ExecuteNonQuery();
            }, cancellationToken).ConfigureAwait(false);

            SqliteConnection.ClearAllPools();

            var candidateDb = new SqliteOfficeDatabase(_databasePath, newPassphrase);
            try
            {
                await candidateDb.InitializeAsync(cancellationToken);
            }
            catch
            {
                candidateDb.Dispose();
                throw;
            }

            _activePassphrase = newPassphrase;
            if (hadActiveSession)
            {
                _activeRuntime = BuildRuntime(candidateDb, _clock);
                if (onActiveSession is not null)
                    await onActiveSession(_activeRuntime, cancellationToken);
            }
            else
            {
                candidateDb.Dispose();
                _activePassphrase = null;
                if (_sessionTokenSha256 is not null)
                    ClearActiveSessionUnsafe();
            }
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        ClearActiveSessionUnsafe();
        _lifecycleGate.Dispose();
        _disposed = true;
    }
}
