using Microsoft.Data.Sqlite;
using NotaryPro.Application.Abstractions;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class AuditLogImmutabilityTests
{
    private const string Key = "SYN-Audit-Only-Example-Passphrase-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AuditLog_RejectsUpdateAndDelete_AndPreservesBothOutcomes()
    {
        var path = Path.Combine(Path.GetTempPath(), $"SYN-audit-{Guid.NewGuid():N}.db");
        try
        {
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            using (var database = new SqliteOfficeDatabase(path, Key))
            {
                await database.InitializeAsync(Ct);
                var repository = new SqliteAuditLogRepository(database);
                await repository.AppendAsync(new AuditLogEntryData(first, 1_800_000_000_000L,
                    "POST /api/SYN-success", null, null, null, "Success", 200), Ct);
                await repository.AppendAsync(new AuditLogEntryData(second, 1_800_000_001_000L,
                    "POST /api/SYN-failure", null, null, "InvalidOperationException", "Failure", 400), Ct);
            }

            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            {
                using var update = connection.CreateCommand();
                update.CommandText = "UPDATE audit_log SET outcome = 'Success' WHERE id = $id;";
                update.Parameters.AddWithValue("$id", second);
                var updateError = Assert.Throws<SqliteException>(() => update.ExecuteNonQuery());
                Assert.Contains("append-only", updateError.Message, StringComparison.OrdinalIgnoreCase);

                using var delete = connection.CreateCommand();
                delete.CommandText = "DELETE FROM audit_log WHERE id = $id;";
                delete.Parameters.AddWithValue("$id", first);
                var deleteError = Assert.Throws<SqliteException>(() => delete.ExecuteNonQuery());
                Assert.Contains("append-only", deleteError.Message, StringComparison.OrdinalIgnoreCase);
            }

            using (var database = new SqliteOfficeDatabase(path, Key))
            {
                await database.InitializeAsync(Ct);
                var entries = await new SqliteAuditLogRepository(database).ListAsync(10, Ct);
                Assert.Equal(2, entries.Count);
                Assert.Contains(entries, item => item.Id == first && item.Outcome == "Success" && item.HttpStatus == 200);
                Assert.Contains(entries, item => item.Id == second && item.Outcome == "Failure" && item.HttpStatus == 400);
            }
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
