using Microsoft.Data.Sqlite;
using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class CrossWorkflowAccountingInvariantsTests
{
    private const string Key = "Synthetic-Only-Cross-Workflow-Invariants-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SdcAllocationHold_And_OfficeDeposit_AreMutuallyExclusiveOnSourceReceipt_UnlessHoldReleased()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));

            var subledgerRepo = new SqliteSdcClientSubledgerRepository(database);
            var subledger = new SdcClientSubledgerService(subledgerRepo, clock);
            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var deposits = new OfficeDepositService(new SqliteOfficeDepositRepository(database), clock);

            var depositor = await subledger.CreateClientAsync("Synthetic Depositor", PartyType.Individual, null, CancellationToken);
            var promoter = await subledger.CreateClientAsync("Synthetic Promoter", PartyType.Organization, null, CancellationToken);
            var file = OfficeFile.Create("SYN-CROSS-HOLD-001", "Synthetic file", new DateOnly(2026, 12, 5), clock.UtcNow);
            await new SqliteOfficeFileRepository(database).AddAsync(file, CancellationToken);

            var receipt = await RegisterAndPostAsync(sdc, LedgerDirection.Receipt, 200000m, "SYN-HOLD-DEPOSIT-RECEIPT");
            var hold = await subledger.HoldReceiptAsync(receipt.Id, Money.FromDinars(50000m), "Verification hold", CancellationToken);

            // Cannot link a deposit while an active hold exists on the SDC receipt.
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                deposits.RegisterDepositAsync(
                    TreasuryAccountCode.SDC, file.Id, depositor.Id, promoter.Id, promoter.Id,
                    Money.FromDinars(200000m), new DateOnly(2026, 12, 5),
                    "SYN-DEPOSIT-BLOCKED-BY-HOLD", null, CancellationToken, receipt.Id));

            // Releasing the hold completely unlocks the source receipt for deposit registration.
            await subledger.ReleaseHoldAsync(hold.Id, Money.FromDinars(50000m), "Confirmed as office deposit", CancellationToken);

            var deposit = await deposits.RegisterDepositAsync(
                TreasuryAccountCode.SDC, file.Id, depositor.Id, promoter.Id, promoter.Id,
                Money.FromDinars(200000m), new DateOnly(2026, 12, 5),
                "SYN-DEPOSIT-AFTER-RELEASE", null, CancellationToken, receipt.Id);
            Assert.Equal(receipt.Id, deposit.SourceLedgerEntryId);

            // Once linked to a deposit, new holds and allocations are rejected, and available amount is zero.
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                subledger.HoldReceiptAsync(receipt.Id, Money.FromDinars(10000m), "Late hold", CancellationToken));

            var availability = Assert.Single(await subledger.ListSdcSourceAvailabilityAsync(CancellationToken));
            Assert.Equal(Money.Zero, availability.AvailableAmount);
            Assert.Equal(Money.FromDinars(200000m), availability.HeldAmount);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task PendingTaxVerificationDeposit_ReportsBlockedItem_InsteadOfSilentlyDisappearing()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 5, 11, 0, 0, TimeSpan.Zero));

            var subledger = new SdcClientSubledgerService(new SqliteSdcClientSubledgerRepository(database), clock);
            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var deposits = new OfficeDepositService(new SqliteOfficeDepositRepository(database), clock);
            var eligibility = new PromoterPaymentEligibilityService(new SqlitePromoterPaymentEligibilityRepository(database));

            var depositor = await subledger.CreateClientAsync("Synthetic Buyer", PartyType.Individual, null, CancellationToken);
            var promoter = await subledger.CreateClientAsync("Synthetic Promoter", PartyType.Organization, null, CancellationToken);
            var file = OfficeFile.Create("SYN-PENDING-TAX-001", "Synthetic file", new DateOnly(2026, 12, 5), clock.UtcNow);
            await new SqliteOfficeFileRepository(database).AddAsync(file, CancellationToken);

            var receipt = await RegisterAndPostAsync(sdc, LedgerDirection.Receipt, 150000m, "SYN-PENDING-TAX-RECEIPT");
            var deposit = await deposits.RegisterDepositAsync(
                TreasuryAccountCode.SDC, file.Id, depositor.Id, promoter.Id, promoter.Id,
                Money.FromDinars(150000m), new DateOnly(2026, 12, 5),
                "SYN-PENDING-TAX-DEPOSIT", null, CancellationToken, receipt.Id);

            var result = await eligibility.GetCandidatesAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);

            Assert.Empty(result.EligibleCandidates);
            var blocked = Assert.Single(result.BlockedItems);
            Assert.Equal(deposit.Id, blocked.Id);
            Assert.Equal(Money.FromDinars(150000m), blocked.Amount);
            Assert.Contains("التحقق الجبائي", blocked.Reason);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task DisbursedLedgerEntry_And_OutgoingChequeNumbers_AreExclusiveAcrossPromoterSettlementAndClientWorkflows()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));

            var subledgerRepo = new SqliteSdcClientSubledgerRepository(database);
            var subledger = new SdcClientSubledgerService(subledgerRepo, clock);
            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var depositRepo = new SqliteOfficeDepositRepository(database);
            var depositService = new OfficeDepositService(depositRepo, clock);
            var taxRepo = new SqliteTaxVerificationRepository(database);
            var taxService = new TaxVerificationService(depositRepo, taxRepo, clock);
            var settlementRepo = new SqliteDepositSettlementRepository(database);
            var settlementService = new DepositSettlementService(depositRepo, taxRepo, settlementRepo, clock);
            var eligibilityService = new PromoterPaymentEligibilityService(new SqlitePromoterPaymentEligibilityRepository(database));
            var batchService = new PromoterPaymentBatchService(eligibilityService, new SqlitePromoterPaymentBatchRepository(database));
            var promoterChequeService = new PromoterPaymentChequeService(batchService, new SqlitePromoterPaymentChequeRepository(database));

            var client = await subledger.CreateClientAsync("Synthetic Client", PartyType.Individual, null, CancellationToken);
            var promoter = await subledger.CreateClientAsync("Synthetic Promoter", PartyType.Organization, null, CancellationToken);
            var taxOffice = await subledger.CreateClientAsync("Synthetic Tax Office", PartyType.Organization, null, CancellationToken);
            var file = OfficeFile.Create("SYN-CROSS-DISB-001", "Synthetic file", new DateOnly(2026, 12, 5), clock.UtcNow);
            await new SqliteOfficeFileRepository(database).AddAsync(file, CancellationToken);

            // 1. Setup deposit with 50,000 DZD tax cheque on SDC.
            var depositReceipt = await RegisterAndPostAsync(sdc, LedgerDirection.Receipt, 200000m, "SYN-CROSS-DEP-REC");
            var deposit = await depositService.RegisterDepositAsync(
                TreasuryAccountCode.SDC, file.Id, client.Id, client.Id, null,
                Money.FromDinars(200000m), new DateOnly(2026, 12, 5),
                "SYN-CROSS-DEPOSIT-001", null, CancellationToken, depositReceipt.Id);
            await taxService.RegisterAsync(
                deposit.Id, "SYN-TAX-DOC-001", new DateOnly(2026, 12, 5),
                taxOffice.Id, Money.FromDinars(50000m), null, CancellationToken);
            var settlement = await settlementService.PrepareAsync(deposit.Id, CancellationToken);
            var settlementSnap = Assert.Single(
                await settlementService.ListAsync(CancellationToken),
                item => item.Settlement.Id == settlement.Id);
            var taxCheque = settlementSnap.Cheques.Single(c => c.Cheque.ChequeType == DepositSettlementChequeType.Tax).Cheque;

            await settlementService.RecordChequeEventAsync(
                taxCheque.Id, DepositSettlementChequeEventType.Issued, clock.UtcNow,
                "CHQ-SDC-SHARED-001", new DateOnly(2026, 12, 5), null, null, null, CancellationToken);
            await settlementService.RecordChequeEventAsync(
                taxCheque.Id, DepositSettlementChequeEventType.Delivered, clock.UtcNow,
                null, null, "SYN-TAX-DELIV-001", null, null, CancellationToken);

            // 2. Setup promoter batch for 50,000 DZD (same amount to test cross-workflow disbursement & cheque number reuse).
            var allocReceipt = await RegisterAndPostAsync(sdc, LedgerDirection.Receipt, 50000m, "SYN-CROSS-ALLOC-REC");
            await subledger.AllocateReceiptAsync(
                client.Id, allocReceipt.Id, Money.FromDinars(50000m),
                new DateOnly(2026, 12, 5), "SYN-CROSS-ALLOC-001", null,
                CancellationToken, file.Id, promoter.Id, null, "PRJ-01", "UNIT-01");

            // Test CancelDraftAsync and immutability of Cancelled batch.
            var cancelledDraft = await batchService.CreateDraftAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            var cancelled = await batchService.CancelDraftAsync(cancelledDraft.Id, CancellationToken);
            Assert.Equal(PromoterPaymentBatchStatus.Cancelled, cancelled.Status);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                batchService.ApproveAsync(cancelled.Id, CancellationToken));

            var draft = await batchService.CreateDraftAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            var approved = await batchService.ApproveAsync(draft.Id, CancellationToken);

            // Reusing the settlement cheque's number on the SDC account (even in lowercase) must fail!
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                promoterChequeService.IssueAsync(
                    approved.Id, "chq-sdc-shared-001", new DateOnly(2026, 12, 5), CancellationToken));

            var promoterCheque = await promoterChequeService.IssueAsync(
                approved.Id, "CHQ-SDC-PROMOTER-002", new DateOnly(2026, 12, 5), CancellationToken);
            await promoterChequeService.RecordLifecycleEventByChequeIdAsync(
                promoterCheque.Id, PromoterPaymentChequeEventType.Delivered,
                "SYN-PROM-DELIV-001", null, null, CancellationToken);

            // 3. Post ONE 50,000 DZD disbursement and clear the settlement tax cheque with it.
            var disbursement = await RegisterAndPostAsync(sdc, LedgerDirection.Disbursement, 50000m, "SYN-CROSS-DISB-50K");
            await settlementService.RecordChequeEventAsync(
                taxCheque.Id, DepositSettlementChequeEventType.Cleared, clock.UtcNow,
                null, null, "SYN-TAX-CLEAR-001", null, disbursement.Id, CancellationToken);

            // Promoter cheque clearing and client subledger payment MUST both reject reusing that disbursement!
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                promoterChequeService.RecordLifecycleEventByChequeIdAsync(
                    promoterCheque.Id, PromoterPaymentChequeEventType.Cleared,
                    "SYN-PROM-CLEAR-REUSE", null, disbursement.Id, CancellationToken));

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                subledger.RecordPaymentAsync(
                    client.Id, disbursement.Id, Money.FromDinars(50000m),
                    new DateOnly(2026, 12, 5), "SYN-CLIENT-PAY-REUSE", null, CancellationToken));

            // Raw SQLite trigger defense-in-depth check on cancelled batch mutation:
            using var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key);
            using var tamperBatch = connection.CreateCommand();
            tamperBatch.CommandText = "UPDATE promoter_payment_batches SET status = 'Draft' WHERE status = 'Cancelled';";
            Assert.Throws<SqliteException>(() => tamperBatch.ExecuteNonQuery());
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    private static async Task<LedgerEntry> RegisterAndPostAsync(
        ISdcLedgerService service,
        LedgerDirection direction,
        decimal amount,
        string reference)
    {
        var entry = await service.RegisterPendingAsync(
            direction, Money.FromDinars(amount), new DateOnly(2026, 12, 5), reference, null, CancellationToken);
        return await service.PostAsync(entry.Id, reference + "-EVIDENCE", CancellationToken);
    }

    private static string NewDatabasePath() =>
        Path.Combine(Path.GetTempPath(), "ComptaOPN-CrossInvariants-Tests", Guid.NewGuid().ToString("N"), "office.db");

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

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }
}
