using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

/// <summary>
/// Fixtures are generated in CI from the actual merged source at schema v17,
/// v18 and v19. They contain synthetic records only; see the generator script.
/// </summary>
public sealed class HistoricalReleaseRestoreTests
{
    private const string Key = "SYN-historical-fixture-only-key-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(19)]
    public async Task Restore_HistoricalReleaseBackup_PreservesSeparatePostedBalances(int version)
    {
        var fixtures = Environment.GetEnvironmentVariable("SDC_OPN_HISTORIC_FIXTURES");
        if (string.IsNullOrWhiteSpace(fixtures))
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("SDC_OPN_REQUIRE_HISTORIC_FIXTURES"));
            Assert.Skip("Historical fixture directory not configured; run scripts/build-historical-fixtures.mjs first.");
        }
        var backup = Path.Combine(fixtures!, $"synthetic-v{version}.db");
        Assert.True(File.Exists(backup), $"Historical v{version} fixture is missing.");
        Assert.False(File.Exists(backup + "-wal"));
        Assert.False(File.Exists(backup + "-shm"));
        var root = Path.Combine(Path.GetTempPath(), $"SYN-historical-restore-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            // In-place upgrade is a separate path from staged restore. Use a
            // disposable copy; never mutate the historical source fixture.
            using (var source = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabaseReadOnly(backup, Key))
            using (var command = source.CreateCommand())
            {
                command.CommandText = "PRAGMA user_version;";
                Assert.Equal(version, Convert.ToInt32(command.ExecuteScalar()));
            }
            var directPath = Path.Combine(root, "direct-upgrade.db");
            File.Copy(backup, directPath);
            using (var direct = new SqliteOfficeDatabase(directPath, Key))
            {
                await direct.InitializeAsync(Ct);
                await direct.InitializeAsync(Ct);
                await AssertBalances(direct);
            }
            using (var direct = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabaseReadOnly(directPath, Key))
            using (var command = direct.CreateCommand())
            {
                command.CommandText = "PRAGMA user_version;";
                Assert.Equal(SqliteOfficeDatabase.CurrentSchemaVersion, Convert.ToInt32(command.ExecuteScalar()));
                command.CommandText = "SELECT COUNT(*) FROM schema_migrations;";
                Assert.Equal((long)(SqliteOfficeDatabase.CurrentSchemaVersion - 1), Convert.ToInt64(command.ExecuteScalar()));
            }

            var target = Path.Combine(root, "office.db");
            using (var existing = new SqliteOfficeDatabase(target, Key))
                await existing.InitializeAsync(Ct);
            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(target, Key))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                command.ExecuteNonQuery();
                command.CommandText = "PRAGMA journal_mode = DELETE;";
                Assert.Equal("delete", Convert.ToString(command.ExecuteScalar()), ignoreCase: true);
            }
            var originalTarget = await File.ReadAllBytesAsync(target, Ct);
            var originalBackup = await File.ReadAllBytesAsync(backup, Ct);
            var restore = await SqliteBackupRestoreService.RestoreEncryptedBackupAsync(backup, target, Key, Ct);
            Assert.NotNull(restore.PreservedPreviousDatabasePath);
            Assert.Equal(originalTarget, await File.ReadAllBytesAsync(restore.PreservedPreviousDatabasePath!, Ct));
            Assert.Equal(originalBackup, await File.ReadAllBytesAsync(backup, Ct));
            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabaseReadOnly(target, Key))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA user_version;";
                Assert.Equal(SqliteOfficeDatabase.CurrentSchemaVersion, Convert.ToInt32(command.ExecuteScalar()));
                if (version >= 19)
                {
                    command.CommandText = "SELECT COUNT(*) FROM document_templates WHERE code = 'client-statement' AND name = 'SYN-HIST-CUSTOM';";
                    Assert.Equal(1L, Convert.ToInt64(command.ExecuteScalar()));
                }
            }
            using var database = new SqliteOfficeDatabase(target, Key);
            await database.InitializeAsync(Ct);
            await AssertBalances(database);
            Assert.Empty(Directory.GetFiles(root, ".*.restore-partial*"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static async Task AssertBalances(SqliteOfficeDatabase database)
    {
        Assert.Equal(12001, (await new SqliteOpnLedgerRepository(database).GetPostedBalanceAsync(Ct)).Centimes);
        Assert.Equal(23002, (await new SqliteSdcLedgerRepository(database).GetPostedBalanceAsync(Ct)).Centimes);
    }
}
