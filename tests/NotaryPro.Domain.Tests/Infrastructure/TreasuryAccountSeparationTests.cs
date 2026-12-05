using Microsoft.Data.Sqlite;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class TreasuryAccountSeparationTests
{
    private const string Key = "Synthetic-Only-Treasury-Separation-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Database_AllowsOnlyOpnAndSdc_AndEachLedgerEntryHasOneAccount()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);

            using var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key);

            using (var accountCount = connection.CreateCommand())
            {
                accountCount.CommandText = "SELECT COUNT(*) FROM treasury_accounts;";
                Assert.Equal(2L, Convert.ToInt64(accountCount.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture));
            }

            using (var accountCodes = connection.CreateCommand())
            {
                accountCodes.CommandText = "SELECT code FROM treasury_accounts ORDER BY code;";
                using var reader = accountCodes.ExecuteReader();
                Assert.True(reader.Read());
                Assert.Equal("OPN", reader.GetString(0));
                Assert.True(reader.Read());
                Assert.Equal("SDC", reader.GetString(0));
                Assert.False(reader.Read());
            }

            using (var invalidAccount = connection.CreateCommand())
            {
                invalidAccount.CommandText = """
                    INSERT INTO treasury_accounts (id, code, display_name, is_active)
                    VALUES ('30000000-0000-4000-8000-000000000003', 'THIRD', 'Unsupported account', 1);
                    """;
                Assert.Throws<SqliteException>(() => invalidAccount.ExecuteNonQuery());
            }

            using (var invalidLedgerEntry = connection.CreateCommand())
            {
                invalidLedgerEntry.CommandText = """
                    INSERT INTO ledger_entries (
                        id, treasury_account_id, direction, amount_centimes, occurred_on,
                        recorded_at_utc_unix_ms, status, reference, evidence_reference,
                        notes, posted_at_utc_unix_ms)
                    VALUES (
                        '40000000-0000-4000-8000-000000000004',
                        '30000000-0000-4000-8000-000000000003',
                        'Receipt', 10000, '2026-12-02', 1796212800000,
                        'PendingEvidence', NULL, NULL, NULL, NULL);
                    """;
                Assert.Throws<SqliteException>(() => invalidLedgerEntry.ExecuteNonQuery());
            }

            var columns = new List<string>();
            using (var tableInfo = connection.CreateCommand())
            {
                tableInfo.CommandText = "PRAGMA table_info(ledger_entries);";
                using var reader = tableInfo.ExecuteReader();
                while (reader.Read())
                    columns.Add(reader.GetString(1));
            }

            Assert.Contains("treasury_account_id", columns);
            Assert.DoesNotContain("from_account_id", columns);
            Assert.DoesNotContain("to_account_id", columns);
            Assert.Equal(1, columns.Count(name => name == "treasury_account_id"));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    private static string NewDatabasePath() =>
        Path.Combine(Path.GetTempPath(), "ComptaOPN-Treasury-Separation-Tests", Guid.NewGuid().ToString("N"), "office.db");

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
