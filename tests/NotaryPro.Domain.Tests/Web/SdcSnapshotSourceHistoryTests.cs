using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;
using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Web;

public sealed class SdcSnapshotSourceHistoryTests
{
    private const string Key = "SYN-source-history-passphrase-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OldPostedSources_RetainReferenceForHoldsAllocationsAndPayments()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-source-history-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "office.db");
            using var vault = new WorkspaceVaultManager(path, Path.Combine(root, "backups"));
            var (_, runtime) = await vault.InitOrUnlockAsync(Key, true, Ct);
            var oldDate = new DateOnly(2026, 1, 15);
            var client = await runtime.ClientSubledger.CreateClientAsync("SYN-CLIENT", PartyType.Individual, null, Ct);
            var source = await runtime.SdcLedger.RegisterPendingAsync(LedgerDirection.Receipt,
                Money.FromCentimes(10_000), oldDate, "SYN-RECEIPT", null, Ct);
            await runtime.SdcLedger.PostAsync(source.Id, "SYN-RECEIPT-EVIDENCE", Ct);
            var payment = await runtime.SdcLedger.RegisterPendingAsync(LedgerDirection.Disbursement,
                Money.FromCentimes(1_000), oldDate, null, null, Ct);
            await runtime.SdcLedger.PostAsync(payment.Id, "SYN-PAYMENT-EVIDENCE", Ct);

            var hold = await runtime.ClientSubledger.HoldReceiptAsync(source.Id,
                Money.FromCentimes(2_000), "SYN-HOLD", Ct);
            var allocation = await runtime.ClientSubledger.AllocateReceiptAsync(client.Id, source.Id,
                Money.FromCentimes(3_000), oldDate, "SYN-ALLOC", null, Ct);
            var paymentEntry = await runtime.ClientSubledger.RecordPaymentAsync(client.Id, payment.Id,
                Money.FromCentimes(500), oldDate, "SYN-PAYMENT", null, Ct);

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
                    FROM treasury_accounts WHERE code = 'SDC';
                    """;
                command.Parameters.AddWithValue("$id", Guid.NewGuid());
                command.Parameters.AddWithValue("$recorded", 1L);
                for (var i = 0; i < 501; i++)
                {
                    command.Parameters["$id"].Value = Guid.NewGuid();
                    command.Parameters["$recorded"].Value = i + 1L;
                    Assert.Equal(1, command.ExecuteNonQuery());
                }
                transaction.Commit();
            }

            var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, Ct);
            Assert.Equal(500, snapshot.SdcLedgerEntries.Count);
            Assert.DoesNotContain(snapshot.SdcLedgerEntries, entry => entry.Id == source.Id.ToString("D"));
            Assert.DoesNotContain(snapshot.SdcLedgerEntries, entry => entry.Id == payment.Id.ToString("D"));
            Assert.Equal("SYN-RECEIPT", Assert.Single(snapshot.SdcAllocationHolds,
                item => item.Id == hold.Id.ToString("D")).SourceReference);
            Assert.Equal("SYN-RECEIPT", Assert.Single(snapshot.SdcClientEntries,
                item => item.Id == allocation.Id.ToString("D")).SourceReference);
            Assert.Equal("SYN-PAYMENT-EVIDENCE", Assert.Single(snapshot.SdcClientEntries,
                item => item.Id == paymentEntry.Id.ToString("D")).SourceReference);
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
