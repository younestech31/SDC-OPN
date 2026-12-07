using Microsoft.Data.Sqlite;
using NotaryPro.Application.Abstractions;
using NotaryPro.Infrastructure.Persistence;
using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Web;

public sealed class VaultRestoreSafetyTests
{
    private const string BackupKey = "SYN-backup-key-for-restore-2026";
    private const string CurrentKey = "SYN-current-key-for-restore-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task InvalidSchemaWithDifferentKey_DoesNotMoveOrReplaceLiveDatabase()
    {
        var root = CreateRoot();
        try
        {
            var dbPath = Path.Combine(root, "office.db");
            using var vault = NewVault(root, dbPath);
            var (_, runtime) = await vault.InitOrUnlockAsync(CurrentKey, true, Ct);
            await SaveMarker(runtime, "SYN-CURRENT-MARKER");
            var foreignPath = Path.Combine(root, "SYN-foreign.db");
            using (var foreign = SqlCipherRuntimeGuard.CreateNewEncryptedDatabase(foreignPath, BackupKey))
            {
                using var command = foreign.CreateCommand();
                command.CommandText = "PRAGMA user_version = 5; CREATE TABLE syn_foreign (value TEXT); INSERT INTO syn_foreign VALUES ('SYN-FOREIGN');";
                command.ExecuteNonQuery();
            }
            var payload = Convert.ToBase64String(await File.ReadAllBytesAsync(foreignPath, Ct));

            await Assert.ThrowsAnyAsync<Exception>(() => vault.RestoreFromBase64Async(BackupKey, payload, Ct));

            Assert.True(File.Exists(dbPath));
            Assert.Empty(Directory.GetFiles(root, "office.db.pre-restore-*"));
            Assert.Empty(Directory.GetFiles(root, ".*.restore-partial"));
            var (_, reopened) = await vault.InitOrUnlockAsync(CurrentKey, false, Ct);
            Assert.Equal("SYN-CURRENT-MARKER", (await reopened.OfficeProfiles.GetAsync(Ct))?.OfficeName);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task DifferentKeyRestore_AtomicallyPreservesCurrentDatabaseAndRestoresBackup()
    {
        var root = CreateRoot();
        try
        {
            var dbPath = Path.Combine(root, "office.db");
            using var vault = NewVault(root, dbPath);
            var (_, runtime) = await vault.InitOrUnlockAsync(BackupKey, true, Ct);
            await SaveMarker(runtime, "SYN-BACKUP-MARKER");
            var backup = await vault.ExportBackupAsync(Ct);
            await vault.RekeyAsync(BackupKey, CurrentKey, Ct);
            await vault.ExecuteWithRuntimeAsync(async (live, _) => { await SaveMarker(live, "SYN-CURRENT-MARKER"); return true; }, Ct);

            var (_, info, restored) = await vault.RestoreFromBase64Async(BackupKey, backup.Base64Content, Ct);

            Assert.Equal("SYN-BACKUP-MARKER", (await restored.OfficeProfiles.GetAsync(Ct))?.OfficeName);
            Assert.NotNull(info.PreservedPreviousPath);
            var archivedPath = Path.Combine(root, info.PreservedPreviousPath!);
            Assert.True(File.Exists(archivedPath));
            using var archivedVault = new WorkspaceVaultManager(archivedPath, Path.Combine(root, "SYN-archived-backups"));
            var (_, archived) = await archivedVault.InitOrUnlockAsync(CurrentKey, false, Ct);
            Assert.Equal("SYN-CURRENT-MARKER", (await archived.OfficeProfiles.GetAsync(Ct))?.OfficeName);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task LockedDifferentKeyDestination_IsNotMovedWithoutItsOwnPassphrase()
    {
        var root = CreateRoot();
        try
        {
            var dbPath = Path.Combine(root, "office.db");
            using var vault = NewVault(root, dbPath);
            var (_, runtime) = await vault.InitOrUnlockAsync(BackupKey, true, Ct);
            await SaveMarker(runtime, "SYN-BACKUP-MARKER");
            var backup = await vault.ExportBackupAsync(Ct);
            await vault.RekeyAsync(BackupKey, CurrentKey, Ct);
            await vault.LockAsync(Ct);

            await Assert.ThrowsAsync<SqliteException>(() => vault.RestoreFromBase64Async(BackupKey, backup.Base64Content, Ct));
            Assert.True(File.Exists(dbPath));
            Assert.Empty(Directory.GetFiles(root, "office.db.pre-restore-*"));
            Assert.Empty(Directory.GetFiles(root, ".*.restore-partial"));
            var (_, reopened) = await vault.InitOrUnlockAsync(CurrentKey, false, Ct);
            Assert.Equal("SYN-BACKUP-MARKER", (await reopened.OfficeProfiles.GetAsync(Ct))?.OfficeName);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(21)]
    public async Task IncompleteApplicationSchema_IsRejectedBeforeReplacingDestination(int schemaVersion)
    {
        var root = CreateRoot();
        try
        {
            var dbPath = Path.Combine(root, "office.db");
            using var vault = NewVault(root, dbPath);
            var (_, runtime) = await vault.InitOrUnlockAsync(CurrentKey, true, Ct);
            await SaveMarker(runtime, "SYN-ORIGINAL-IS-SAFE");

            // These three names satisfy the old shallow check, but have no
            // application columns or remaining tables. SQLite itself is healthy.
            var foreignPath = Path.Combine(root, "SYN-incomplete.db");
            using (var foreign = SqlCipherRuntimeGuard.CreateNewEncryptedDatabase(foreignPath, BackupKey))
            using (var command = foreign.CreateCommand())
            {
                command.CommandText = $"""
                    CREATE TABLE office_files (id INTEGER PRIMARY KEY);
                    CREATE TABLE cash_movements (id INTEGER PRIMARY KEY);
                    CREATE TABLE office_parties (id INTEGER PRIMARY KEY);
                    PRAGMA user_version = {schemaVersion};
                    """;
                command.ExecuteNonQuery();
                command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                command.ExecuteNonQuery();
                command.CommandText = "PRAGMA journal_mode = DELETE;";
                Assert.Equal("delete", Convert.ToString(command.ExecuteScalar()), ignoreCase: true);
            }
            var payload = Convert.ToBase64String(await File.ReadAllBytesAsync(foreignPath, Ct));

            await Assert.ThrowsAnyAsync<Exception>(() => vault.RestoreFromBase64Async(BackupKey, payload, Ct));
            Assert.True(File.Exists(dbPath));
            Assert.Empty(Directory.GetFiles(root, "office.db.pre-restore-*"));
            Assert.Empty(Directory.GetFiles(root, ".*.restore-partial"));
            var (_, reopened) = await vault.InitOrUnlockAsync(CurrentKey, false, Ct);
            Assert.Equal("SYN-ORIGINAL-IS-SAFE", (await reopened.OfficeProfiles.GetAsync(Ct))?.OfficeName);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static async Task SaveMarker(UnlockedWorkspaceRuntime runtime, string marker) =>
        await runtime.OfficeProfiles.UpsertAsync(new OfficeProfileData(marker, "SYN-NAME", "SYN-ADDRESS", "SYN-REGION", "SYN-ID"),
            runtime.Clock.UtcNow.ToUnixTimeMilliseconds(), Ct);

    private static string CreateRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-restore-safety-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    private static WorkspaceVaultManager NewVault(string root, string dbPath) => new(dbPath, Path.Combine(root, "backups"));
}
