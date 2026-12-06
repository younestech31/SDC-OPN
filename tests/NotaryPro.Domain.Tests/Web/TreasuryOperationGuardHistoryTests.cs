using Microsoft.Data.Sqlite;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;
using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Web;

public sealed class TreasuryOperationGuardHistoryTests
{
    private const string Key = "SYN-guard-history-passphrase-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(TreasuryAccountCode.OPN)]
    [InlineData(TreasuryAccountCode.SDC)]
    public async Task DuplicateOlderThanRecent500_IsRejectedWithoutMixingAccounts(TreasuryAccountCode account)
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-guard-history-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "office.db");
        try
        {
            using var vault = new WorkspaceVaultManager(path, Path.Combine(root, "backups"));
            var (_, runtime) = await vault.InitOrUnlockAsync(Key, true, Ct);
            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            using (var transaction = connection.BeginTransaction())
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = """
                    INSERT INTO ledger_entries
                    (id, treasury_account_id, direction, amount_centimes, occurred_on,
                     recorded_at_utc_unix_ms, status, reference)
                    SELECT $id, id, 'Receipt', $amount, $date, $recorded, 'PendingEvidence', $reference
                    FROM treasury_accounts WHERE code = $account;
                    """;
                command.Parameters.AddWithValue("$id", Guid.NewGuid());
                command.Parameters.AddWithValue("$amount", 12345L);
                command.Parameters.AddWithValue("$date", "2026-01-01");
                command.Parameters.AddWithValue("$recorded", 1_800_000_000_000L);
                command.Parameters.AddWithValue("$reference", "SYN-OLDER-DUPLICATE");
                command.Parameters.AddWithValue("$account", account.ToString());
                Assert.Equal(1, command.ExecuteNonQuery());

                // The matching entry is older by date than all 501 unrelated entries.
                for (var i = 0; i < 501; i++)
                {
                    command.Parameters["$id"].Value = Guid.NewGuid();
                    command.Parameters["$amount"].Value = 1L + i;
                    command.Parameters["$date"].Value = "2026-02-01";
                    command.Parameters["$recorded"].Value = 1_800_000_000_001L + i;
                    command.Parameters["$reference"].Value = $"SYN-FILLER-{i}";
                    Assert.Equal(1, command.ExecuteNonQuery());
                }
                transaction.Commit();
            }

            var older = new DateOnly(2026, 1, 1);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                TreasuryOperationGuard.EnsureNoDuplicateOperationAsync(runtime, account,
                    LedgerDirection.Receipt, Money.FromCentimes(12345), older,
                    "  syn-older-duplicate  ", Ct));

            // A matching-looking operation in the other account remains distinct.
            var other = account == TreasuryAccountCode.OPN ? TreasuryAccountCode.SDC : TreasuryAccountCode.OPN;
            await TreasuryOperationGuard.EnsureNoDuplicateOperationAsync(runtime, other,
                LedgerDirection.Receipt, Money.FromCentimes(12345), older, "SYN-OLDER-DUPLICATE", Ct);
            await TreasuryOperationGuard.EnsureNoDuplicateOperationAsync(runtime, account,
                LedgerDirection.Receipt, Money.FromCentimes(12345), older, "SYN-DIFFERENT", Ct);
        }
        finally { Directory.Delete(root, recursive: true); }
    }
    [Theory]
    [InlineData(TreasuryAccountCode.OPN)]
    [InlineData(TreasuryAccountCode.SDC)]
    public async Task CandidateFiltering_PreservesReferenceAndStatusSemantics(TreasuryAccountCode account)
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-guard-semantics-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "office.db");
            using var vault = new WorkspaceVaultManager(path, Path.Combine(root, "backups"));
            var (_, runtime) = await vault.InitOrUnlockAsync(Key, true, Ct);
            var newestId = Guid.NewGuid();
            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            using (var transaction = connection.BeginTransaction())
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = """
                    INSERT INTO ledger_entries
                    (id, treasury_account_id, direction, amount_centimes, occurred_on,
                     recorded_at_utc_unix_ms, status, reference, evidence_reference, posted_at_utc_unix_ms)
                    SELECT $id, id, 'Receipt', 12345, $date, $recorded, $status, $reference,
                           $evidence, $posted FROM treasury_accounts WHERE code = $account;
                    """;
                command.Parameters.AddWithValue("$id", Guid.NewGuid());
                command.Parameters.AddWithValue("$date", "2026-03-01");
                command.Parameters.AddWithValue("$recorded", 1_800_000_000_000L);
                command.Parameters.AddWithValue("$status", "PendingEvidence");
                command.Parameters.AddWithValue("$reference", "  ÉCOLE  ");
                command.Parameters.AddWithValue("$evidence", DBNull.Value);
                command.Parameters.AddWithValue("$posted", DBNull.Value);
                command.Parameters.AddWithValue("$account", account.ToString());
                Assert.Equal(1, command.ExecuteNonQuery());

                // Both pending and posted records count; preserve the previous newest-match selection.
                command.Parameters["$id"].Value = newestId;
                command.Parameters["$recorded"].Value = 1_800_000_000_001L;
                command.Parameters["$status"].Value = "Posted";
                command.Parameters["$reference"].Value = "école";
                command.Parameters["$evidence"].Value = "SYN-EVIDENCE";
                command.Parameters["$posted"].Value = 1_800_000_000_002L;
                Assert.Equal(1, command.ExecuteNonQuery());

                command.Parameters["$id"].Value = Guid.NewGuid();
                command.Parameters["$date"].Value = "2026-03-02";
                command.Parameters["$status"].Value = "PendingEvidence";
                command.Parameters["$reference"].Value = DBNull.Value;
                command.Parameters["$evidence"].Value = DBNull.Value;
                command.Parameters["$posted"].Value = DBNull.Value;
                Assert.Equal(1, command.ExecuteNonQuery());

                command.Parameters["$id"].Value = Guid.NewGuid();
                command.Parameters["$date"].Value = "2026-03-03";
                command.Parameters["$reference"].Value = "   ";
                Assert.Equal(1, command.ExecuteNonQuery());
                transaction.Commit();
            }

            var amount = Money.FromCentimes(12345);
            var date = new DateOnly(2026, 3, 1);
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                TreasuryOperationGuard.EnsureNoDuplicateOperationAsync(runtime, account,
                    LedgerDirection.Receipt, amount, date, "\u00a0École\u00a0", Ct));
            Assert.Contains(newestId.ToString("D"), exception.Message);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                TreasuryOperationGuard.EnsureNoDuplicateOperationAsync(runtime, account,
                    LedgerDirection.Receipt, amount, new DateOnly(2026, 3, 2), "  ", Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                TreasuryOperationGuard.EnsureNoDuplicateOperationAsync(runtime, account,
                    LedgerDirection.Receipt, amount, new DateOnly(2026, 3, 3), null, Ct));

            // Different direction, amount, date and reference are not duplicates.
            await TreasuryOperationGuard.EnsureNoDuplicateOperationAsync(runtime, account,
                LedgerDirection.Disbursement, amount, date, "école", Ct);
            await TreasuryOperationGuard.EnsureNoDuplicateOperationAsync(runtime, account,
                LedgerDirection.Receipt, Money.FromCentimes(12346), date, "école", Ct);
            await TreasuryOperationGuard.EnsureNoDuplicateOperationAsync(runtime, account,
                LedgerDirection.Receipt, amount, new DateOnly(2026, 3, 4), "école", Ct);
            await TreasuryOperationGuard.EnsureNoDuplicateOperationAsync(runtime, account,
                LedgerDirection.Receipt, amount, date, "ecole", Ct);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

}
