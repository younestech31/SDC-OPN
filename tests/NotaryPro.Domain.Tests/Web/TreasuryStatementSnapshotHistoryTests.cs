using Microsoft.Data.Sqlite;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;
using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Web;

public sealed class TreasuryStatementSnapshotHistoryTests
{
    private const string Key = "SYN-statement-history-passphrase-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task StatementSnapshot_UsesFullPeriod_NotJustRecentLedgerWindow()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-statement-history-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "office.db");
            using var vault = new WorkspaceVaultManager(path, Path.Combine(root, "backups"));
            var (_, runtime) = await vault.InitOrUnlockAsync(Key, true, Ct);
            var date = new DateOnly(2026, 1, 15);
            var ids = new Dictionary<TreasuryAccountCode, Guid>();
            foreach (var account in new[] { TreasuryAccountCode.OPN, TreasuryAccountCode.SDC })
            {
                var receiptAmount = Money.FromCentimes(account == TreasuryAccountCode.OPN ? 10_000 : 20_000);
                var receipt = account == TreasuryAccountCode.OPN
                    ? await runtime.OpnLedger.RegisterPendingAsync(LedgerDirection.Receipt, receiptAmount, date, "SYN-MATCHED", null, Ct)
                    : await runtime.SdcLedger.RegisterPendingAsync(LedgerDirection.Receipt, receiptAmount, date, "SYN-MATCHED", null, Ct);
                if (account == TreasuryAccountCode.OPN)
                    await runtime.OpnLedger.PostAsync(receipt.Id, "SYN-PROOF", Ct);
                else
                    await runtime.SdcLedger.PostAsync(receipt.Id, "SYN-PROOF", Ct);

                var debit = account == TreasuryAccountCode.OPN
                    ? await runtime.OpnLedger.RegisterPendingAsync(LedgerDirection.Disbursement, Money.FromCentimes(2_000), date, "SYN-UNMATCHED", null, Ct)
                    : await runtime.SdcLedger.RegisterPendingAsync(LedgerDirection.Disbursement, Money.FromCentimes(2_000), date, "SYN-UNMATCHED", null, Ct);
                if (account == TreasuryAccountCode.OPN)
                    await runtime.OpnLedger.PostAsync(debit.Id, "SYN-PROOF", Ct);
                else
                    await runtime.SdcLedger.PostAsync(debit.Id, "SYN-PROOF", Ct);

                // Pending movement in the statement period must not affect totals.
                if (account == TreasuryAccountCode.OPN)
                    await runtime.OpnLedger.RegisterPendingAsync(LedgerDirection.Receipt, Money.FromCentimes(70_000), date, "SYN-PENDING", null, Ct);
                else
                    await runtime.SdcLedger.RegisterPendingAsync(LedgerDirection.Receipt, Money.FromCentimes(70_000), date, "SYN-PENDING", null, Ct);

                var closing = Money.FromCentimes(1_000 + receiptAmount.Centimes - 2_000);
                var statement = await runtime.Reconciliation.CreateStatementAsync(account, $"SYN-{account}",
                    new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), Money.FromCentimes(1_000), closing, Ct);
                ids.Add(account, statement.Id);
                var line = await runtime.Reconciliation.AddStatementLineAsync(statement.Id,
                    LedgerDirection.Receipt, receiptAmount, date, "SYN-LINE", null, Ct);
                await runtime.Reconciliation.MatchStatementLineAsync(line.Id, receipt.Id, Ct);
            }

            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            using (var transaction = connection.BeginTransaction())
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = """
                    INSERT INTO ledger_entries
                    (id, treasury_account_id, direction, amount_centimes, occurred_on,
                     recorded_at_utc_unix_ms, status, reference)
                    SELECT $id, id, 'Receipt', 1, '2026-02-01', $recorded, 'PendingEvidence', 'SYN-FILLER'
                    FROM treasury_accounts WHERE code = $account;
                    """;
                command.Parameters.AddWithValue("$id", Guid.NewGuid());
                command.Parameters.AddWithValue("$recorded", 1L);
                command.Parameters.AddWithValue("$account", "OPN");
                foreach (var account in new[] { "OPN", "SDC" })
                {
                    command.Parameters["$account"].Value = account;
                    for (var i = 0; i < 501; i++)
                    {
                        command.Parameters["$id"].Value = Guid.NewGuid();
                        command.Parameters["$recorded"].Value = i + 1L;
                        Assert.Equal(1, command.ExecuteNonQuery());
                    }
                }
                // An extra posted movement outside January checks that each
                // statement still filters to its own period after the range query.
                command.CommandText = """
                    INSERT INTO ledger_entries
                    (id, treasury_account_id, direction, amount_centimes, occurred_on,
                     recorded_at_utc_unix_ms, status, reference, evidence_reference, posted_at_utc_unix_ms)
                    SELECT $id, id, 'Receipt', 7, '2026-02-01', $recorded, 'Posted', 'SYN-FEB', 'SYN-PROOF', 900
                    FROM treasury_accounts WHERE code = $account;
                    """;
                foreach (var account in new[] { "OPN", "SDC" })
                {
                    command.Parameters["$account"].Value = account;
                    command.Parameters["$id"].Value = Guid.NewGuid();
                    command.Parameters["$recorded"].Value = 800L;
                    Assert.Equal(1, command.ExecuteNonQuery());
                }
                transaction.Commit();
            }

            var februaryIds = new Dictionary<TreasuryAccountCode, Guid>();
            foreach (var account in new[] { TreasuryAccountCode.OPN, TreasuryAccountCode.SDC })
            {
                var statement = await runtime.Reconciliation.CreateStatementAsync(account, $"SYN-FEB-{account}",
                    new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28),
                    Money.FromCentimes(1_234), Money.FromCentimes(1_241), Ct);
                februaryIds.Add(account, statement.Id);
            }

            var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, Ct);
            foreach (var account in new[] { TreasuryAccountCode.OPN, TreasuryAccountCode.SDC })
            {
                var dto = Assert.Single(snapshot.Statements, item => item.Id == ids[account].ToString("D"));
                var summary = await runtime.Reconciliation.GetSummaryAsync(ids[account], Ct);
                Assert.Equal(2, dto.PostedInPeriodCount);
                Assert.Equal(1, dto.UnmatchedLedgerEntryCount);
                Assert.Equal(1, dto.MatchedCount);
                Assert.Equal(summary.CalculatedLedgerClosingBalance.Centimes, dto.ExpectedClosingCentimes);
                Assert.Equal(summary.Difference.Centimes, dto.DifferenceCentimes);
                Assert.Equal(0, dto.DifferenceCentimes);
                Assert.Equal("SYN-MATCHED", Assert.Single(dto.Lines).MatchedLedgerLabel);

                var february = Assert.Single(snapshot.Statements, item => item.Id == februaryIds[account].ToString("D"));
                Assert.Equal(1, february.PostedInPeriodCount);
                Assert.Equal(1, february.UnmatchedLedgerEntryCount);
                Assert.Equal(1_241, february.ExpectedClosingCentimes);
                Assert.Equal(0, february.DifferenceCentimes);
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
