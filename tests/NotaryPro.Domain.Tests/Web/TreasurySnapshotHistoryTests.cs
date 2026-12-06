using Microsoft.Data.Sqlite;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;
using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Web;

public sealed class TreasurySnapshotHistoryTests
{
    private const string Key = "SYN-snapshot-history-passphrase-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RunningBalances_IncludeOlderPostedHistory_SeparatelyForBothAccounts()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-snapshot-history-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "office.db");
            using var vault = new WorkspaceVaultManager(path, Path.Combine(root, "backups"));
            var (_, runtime) = await vault.InitOrUnlockAsync(Key, true, Ct);
            var ids = new Dictionary<string, (Guid Receipt, Guid Disbursement)>();
            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            using (var transaction = connection.BeginTransaction())
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = """
                    INSERT INTO ledger_entries
                    (id, treasury_account_id, direction, amount_centimes, occurred_on,
                     recorded_at_utc_unix_ms, status, reference, evidence_reference, posted_at_utc_unix_ms)
                    SELECT $id, id, $direction, $amount, $date, $recorded, $status, $reference,
                           $evidence, $posted FROM treasury_accounts WHERE code = $account;
                    """;
                command.Parameters.AddWithValue("$id", Guid.NewGuid());
                command.Parameters.AddWithValue("$direction", "Receipt");
                command.Parameters.AddWithValue("$amount", 1L);
                command.Parameters.AddWithValue("$date", "2026-01-01");
                command.Parameters.AddWithValue("$recorded", 1_800_000_000_000L);
                command.Parameters.AddWithValue("$status", "Posted");
                command.Parameters.AddWithValue("$reference", "SYN-OLD");
                command.Parameters.AddWithValue("$evidence", "SYN-EVIDENCE");
                command.Parameters.AddWithValue("$posted", 1_800_000_001_000L);
                command.Parameters.AddWithValue("$account", "OPN");

                void Insert(Guid id, string direction, long amount, string date, long recorded, bool posted)
                {
                    command.Parameters["$id"].Value = id;
                    command.Parameters["$direction"].Value = direction;
                    command.Parameters["$amount"].Value = amount;
                    command.Parameters["$date"].Value = date;
                    command.Parameters["$recorded"].Value = recorded;
                    command.Parameters["$status"].Value = posted ? "Posted" : "PendingEvidence";
                    command.Parameters["$reference"].Value = $"SYN-{id:N}";
                    command.Parameters["$evidence"].Value = posted ? "SYN-EVIDENCE" : DBNull.Value;
                    command.Parameters["$posted"].Value = posted ? 1_800_000_001_000L : DBNull.Value;
                    Assert.Equal(1, command.ExecuteNonQuery());
                }

                foreach (var account in new[] { "OPN", "SDC" })
                {
                    command.Parameters["$account"].Value = account;
                    Insert(Guid.NewGuid(), "Receipt", account == "OPN" ? 10_000 : 20_000, "2026-01-01", 1, true);
                    Insert(Guid.NewGuid(), "Disbursement", 1_000, "2026-01-02", 2, true);
                    Insert(Guid.NewGuid(), "Receipt", 70_000, "2026-01-03", 3, false);
                    var receiptId = Guid.NewGuid();
                    var disbursementId = Guid.NewGuid();
                    ids.Add(account, (receiptId, disbursementId));
                    // 501 newer movements push the older history outside the UI window.
                    for (var i = 0; i < 499; i++)
                        Insert(Guid.NewGuid(), "Receipt", 1, "2026-02-01", 100 + i, false);
                    Insert(receiptId, "Receipt", 100, "2026-02-01", 599, true);
                    Insert(disbursementId, "Disbursement", 25, "2026-02-01", 600, true);
                }
                transaction.Commit();
            }

            var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, Ct);
            foreach (var account in new[] { "OPN", "SDC" })
            {
                var entries = account == "OPN" ? snapshot.OpnLedgerEntries : snapshot.SdcLedgerEntries;
                Assert.Equal(500, entries.Count);
                var baseline = account == "OPN" ? 9_000L : 19_000L;
                var receipt = Assert.Single(entries, entry => entry.Id == ids[account].Receipt.ToString("D"));
                var disbursement = Assert.Single(entries, entry => entry.Id == ids[account].Disbursement.ToString("D"));
                Assert.Equal(baseline, receipt.PreviousBalanceCentimes);
                Assert.Equal(baseline + 100, receipt.NewBalanceCentimes);
                Assert.Equal(baseline + 100, disbursement.PreviousBalanceCentimes);
                Assert.Equal(baseline + 75, disbursement.NewBalanceCentimes);
                var pending = Assert.Single(entries, entry => entry.RecordedAtUtcUnixMs == 101);
                Assert.Equal("PendingEvidence", pending.Status);
                Assert.Equal(baseline, pending.PreviousBalanceCentimes);
                Assert.Equal(baseline, pending.NewBalanceCentimes);
                var accountDto = Assert.Single(snapshot.Accounts, a => a.Code == account);
                Assert.Equal(baseline + 75, accountDto.BalanceCentimes);
                Assert.Equal(500, accountDto.PendingCount); // 499 recent + one older pending
                Assert.Equal(4, accountDto.PostedCount); // two recent + two older posted
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }
    [Fact]
    public async Task RunningBalances_SameTimestampAtWindowBoundary_UseStableRepositoryOrder()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-snapshot-ties-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "office.db");
            using var vault = new WorkspaceVaultManager(path, Path.Combine(root, "backups"));
            var (_, runtime) = await vault.InitOrUnlockAsync(Key, true, Ct);
            var ids = new List<string>();
            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            using (var transaction = connection.BeginTransaction())
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = """
                    INSERT INTO ledger_entries
                    (id, treasury_account_id, direction, amount_centimes, occurred_on,
                     recorded_at_utc_unix_ms, status, reference, evidence_reference, posted_at_utc_unix_ms)
                    SELECT $id, id, 'Receipt', 1, '2026-02-01', 100, 'Posted', 'SYN', 'SYN-EVIDENCE', 200
                    FROM treasury_accounts WHERE code = 'OPN';
                    """;
                command.Parameters.AddWithValue("$id", Guid.NewGuid());
                for (var i = 0; i < 501; i++)
                {
                    var id = Guid.NewGuid();
                    ids.Add(id.ToString("D"));
                    command.Parameters["$id"].Value = id;
                    Assert.Equal(1, command.ExecuteNonQuery());
                }
                transaction.Commit();
            }

            var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, Ct);
            var entries = snapshot.OpnLedgerEntries;
            Assert.Equal(ids.OrderByDescending(id => id, StringComparer.Ordinal).Take(500), entries.Select(e => e.Id));
            Assert.Equal(501, Assert.Single(snapshot.Accounts, a => a.Code == "OPN").BalanceCentimes);
            Assert.Equal(501, entries[0].NewBalanceCentimes);
            Assert.Equal(1, entries[^1].PreviousBalanceCentimes);
            for (var i = 0; i < entries.Count; i++)
            {
                Assert.Equal(501L - i, entries[i].NewBalanceCentimes);
                Assert.Equal(500L - i, entries[i].PreviousBalanceCentimes);
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task AccountStatusCounts_AreScopedAndReflectPostingTransitions()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-snapshot-counts-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            using var vault = new WorkspaceVaultManager(Path.Combine(root, "office.db"), Path.Combine(root, "backups"));
            var (_, runtime) = await vault.InitOrUnlockAsync(Key, true, Ct);
            var empty = await WorkspaceSnapshotBuilder.BuildAsync(runtime, Ct);
            Assert.All(empty.Accounts, account => { Assert.Equal(0, account.PendingCount); Assert.Equal(0, account.PostedCount); });

            var date = new DateOnly(2026, 3, 1);
            var opn = await runtime.OpnLedger.RegisterPendingAsync(LedgerDirection.Receipt,
                Money.FromCentimes(100), date, "SYN-OPN", null, Ct);
            await runtime.SdcLedger.RegisterPendingAsync(LedgerDirection.Receipt,
                Money.FromCentimes(200), date, "SYN-SDC-1", null, Ct);
            await runtime.SdcLedger.RegisterPendingAsync(LedgerDirection.Receipt,
                Money.FromCentimes(300), date, "SYN-SDC-2", null, Ct);

            var pending = await WorkspaceSnapshotBuilder.BuildAsync(runtime, Ct);
            Assert.Equal(1, Assert.Single(pending.Accounts, a => a.Code == "OPN").PendingCount);
            Assert.Equal(2, Assert.Single(pending.Accounts, a => a.Code == "SDC").PendingCount);
            await runtime.OpnLedger.PostAsync(opn.Id, "SYN-PROOF", Ct);
            var posted = await WorkspaceSnapshotBuilder.BuildAsync(runtime, Ct);
            var opnDto = Assert.Single(posted.Accounts, a => a.Code == "OPN");
            var sdcDto = Assert.Single(posted.Accounts, a => a.Code == "SDC");
            Assert.Equal(0, opnDto.PendingCount);
            Assert.Equal(1, opnDto.PostedCount);
            Assert.Equal(100, opnDto.BalanceCentimes);
            Assert.Equal(2, sdcDto.PendingCount);
            Assert.Equal(0, sdcDto.PostedCount);
            Assert.Equal(0, sdcDto.BalanceCentimes);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

}
