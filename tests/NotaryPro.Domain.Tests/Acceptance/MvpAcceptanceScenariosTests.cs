using Microsoft.Data.Sqlite;
using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;
using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Acceptance;

/// <summary>
/// Automated evidence for the 12/12 MVP Charter acceptance scenarios
/// (docs/mvp-scope.md — Section 5). Synthetic data only (SYN-/SIM- prefixes).
/// These tests complement — and must never regress — the existing financial
/// unit tests.
/// </summary>
public sealed class MvpAcceptanceScenariosTests
{
    private const string Key = "Synthetic-Only-MVP-Acceptance-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    // ---------------------------------------------------------------- MVP-01
    [Fact]
    public async Task MVP01_OpnAndSdcRemainStrictlySeparate_WithExactExpectedBalances()
    {
        var path = NewDatabasePath("MVP01");
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));

            var opn = new OpnLedgerService(new SqliteOpnLedgerRepository(database), clock);
            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);

            // OPN: 1,200,000 opening + 250,000 receipt − 80,000 disbursement = 1,370,000
            await PostAsync(opn, LedgerDirection.Receipt, 1200000m, new DateOnly(2026, 12, 1), "SYN-MVP01-OPN-OPEN");
            await PostAsync(opn, LedgerDirection.Receipt, 250000m, new DateOnly(2026, 12, 2), "SYN-MVP01-OPN-REC");
            await PostAsync(opn, LedgerDirection.Disbursement, 80000m, new DateOnly(2026, 12, 3), "SYN-MVP01-OPN-PAY");

            // SDC: 4,000,000 receipt − 500,000 disbursement = 3,500,000
            await PostAsync(sdc, LedgerDirection.Receipt, 4000000m, new DateOnly(2026, 12, 1), "SYN-MVP01-SDC-REC");
            await PostAsync(sdc, LedgerDirection.Disbursement, 500000m, new DateOnly(2026, 12, 2), "SYN-MVP01-SDC-PAY");

            Assert.Equal(Money.FromDinars(1370000m), await opn.GetPostedBalanceAsync(CancellationToken));
            Assert.Equal(Money.FromDinars(3500000m), await sdc.GetPostedBalanceAsync(CancellationToken));

            // NEG-01: one entry can never belong to both accounts.
            var opnRepo = new SqliteOpnLedgerRepository(database);
            var sdcRepo = new SqliteSdcLedgerRepository(database);
            var opnEntry = await opn.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(10m), new DateOnly(2026, 12, 4),
                "SYN-MVP01-CROSS", null, CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() => sdcRepo.AddAsync(opnEntry, CancellationToken));

            // Payment-method metadata roundtrip (optional, additive).
            var withMethod = await opn.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(25m), new DateOnly(2026, 12, 4),
                "SYN-MVP01-METHOD", null, CancellationToken, PaymentMethod.Cheque);
            var reread = await opnRepo.GetByIdAsync(withMethod.Id, CancellationToken);
            Assert.NotNull(reread);
            Assert.Equal(PaymentMethod.Cheque, reread.PaymentMethod);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    // ---------------------------------------------------------------- MVP-02
    [Fact]
    public async Task MVP02_IncomingLoanCheque_AffectsSdcOnlyOnce_WhenCollected()
    {
        var path = NewDatabasePath("MVP02");
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));

            var parties = new SqliteSdcClientSubledgerRepository(database);
            var bank = await AddPartyAsync(parties, "SIM-BANK-MVP02", PartyType.Organization, clock);
            var borrower = await AddPartyAsync(parties, "SIM-BORROWER-MVP02", PartyType.Individual, clock);
            var promoter = await AddPartyAsync(parties, "SIM-PROMOTER-MVP02", PartyType.Organization, clock);
            var file = await AddFileAsync(database, "SIM-FILE-MVP02", clock);

            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var cheques = new IncomingLoanChequeService(new SqliteIncomingLoanChequeRepository(database), clock);

            var cheque = await cheques.RegisterAsync(
                bank.Id, "SIM-BANK-001", new DateOnly(2026, 11, 28),
                Money.FromDinars(8500000m), Money.FromDinars(8500000m), Money.FromDinars(8500000m),
                borrower.Id, file.Id, promoter.Id,
                "SIM-LOAN-MVP02", "SIM-PROJECT-MVP02", "SIM-UNIT-MVP02", null, CancellationToken);

            await cheques.RecordEventAsync(
                cheque.Id, IncomingLoanChequeEventType.Deposited, "SIM-BORD-MVP02", null, null, CancellationToken);
            await cheques.RecordEventAsync(
                cheque.Id, IncomingLoanChequeEventType.PendingCollection, "SIM-COMP-MVP02", null, null, CancellationToken);

            // 1. Before collection: cheque is pending, SDC balance effect = 0.
            Assert.Equal(Money.Zero, await sdc.GetPostedBalanceAsync(CancellationToken));
            var pendingSnapshot = await cheques.GetAsync(cheque.Id, CancellationToken);
            Assert.NotNull(pendingSnapshot);
            Assert.Equal(IncomingLoanChequeStatus.PendingCollection, pendingSnapshot.Status);

            // 2. Collection requires an exact posted SDC receipt (8,500,000).
            var receipt = await PostAsync(sdc, LedgerDirection.Receipt, 8500000m, new DateOnly(2026, 12, 1), "SIM-AVIS-MVP02");
            await cheques.RecordEventAsync(
                cheque.Id, IncomingLoanChequeEventType.Collected, "SIM-AVIS-MVP02", null, receipt.Id, CancellationToken);
            Assert.Equal(Money.FromDinars(8500000m), await sdc.GetPostedBalanceAsync(CancellationToken));

            // 3. Re-sending the collection confirmation never creates a second receipt.
            await Assert.ThrowsAsync<InvalidOperationException>(() => cheques.RecordEventAsync(
                cheque.Id, IncomingLoanChequeEventType.Collected, "SIM-AVIS-MVP02-DUP", null, receipt.Id, CancellationToken));
            var collectedSnapshot = await cheques.GetAsync(cheque.Id, CancellationToken);
            Assert.NotNull(collectedSnapshot);
            Assert.Equal(IncomingLoanChequeStatus.Collected, collectedSnapshot.Status);
            Assert.Equal(1, collectedSnapshot.Events.Count(ev => ev.EventType == IncomingLoanChequeEventType.Collected));
            Assert.Equal(Money.FromDinars(8500000m), await sdc.GetPostedBalanceAsync(CancellationToken));

            var sdcRepo = new SqliteSdcLedgerRepository(database);
            var accountId = await sdcRepo.GetAccountIdAsync(CancellationToken);
            var postedReceipts = (await sdc.ListRecentAsync(500, CancellationToken))
                .Count(e => e.Status == LedgerEntryStatus.Posted
                    && e.Direction == LedgerDirection.Receipt
                    && e.TreasuryAccountId == accountId);
            Assert.Equal(1, postedReceipts);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    // ---------------------------------------------------------------- MVP-03
    [Fact]
    public async Task MVP03_PartialAllocation_NeverExceedsTheCollectedSource()
    {
        var path = NewDatabasePath("MVP03");
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));

            var partyRepo = new SqliteSdcClientSubledgerRepository(database);
            var promoter = await AddPartyAsync(partyRepo, "SIM-PROMOTER-MVP03", PartyType.Organization, clock);
            var client = await AddPartyAsync(partyRepo, "SIM-CLIENT-MVP03", PartyType.Individual, clock);
            var fileA = await AddFileAsync(database, "SIM-FILE-A-MVP03", clock);
            var fileB = await AddFileAsync(database, "SIM-FILE-B-MVP03", clock);

            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var subledger = new SdcClientSubledgerService(partyRepo, clock);

            var source = await PostAsync(sdc, LedgerDirection.Receipt, 8500000m, new DateOnly(2026, 12, 1), "SIM-SOURCE-MVP03");

            var alloc1 = await subledger.AllocateReceiptAsync(
                client.Id, source.Id, Money.FromDinars(5000000m), new DateOnly(2026, 12, 2),
                "SIM-ALLOC-A-MVP03", null, CancellationToken, fileA.Id, promoter.Id, promoter.Id,
                "SIM-PROJECT-MVP03", "SIM-UNIT-A-MVP03");
            var alloc2 = await subledger.AllocateReceiptAsync(
                client.Id, source.Id, Money.FromDinars(2500000m), new DateOnly(2026, 12, 2),
                "SIM-ALLOC-B-MVP03", null, CancellationToken, fileB.Id, promoter.Id, promoter.Id,
                "SIM-PROJECT-MVP03", "SIM-UNIT-B-MVP03");

            var totals = await subledger.GetDistributionTotalsAsync(CancellationToken);
            Assert.Equal(Money.FromDinars(8500000m), totals.PostedReceipts);
            Assert.Equal(Money.FromDinars(7500000m), totals.DistributedReceipts);
            Assert.Equal(Money.FromDinars(1000000m), totals.AvailableUnallocatedReceipts);

            // Attempting to allocate 1,100,000 more (1,000,000 remaining) is rejected.
            await Assert.ThrowsAsync<InvalidOperationException>(() => subledger.AllocateReceiptAsync(
                client.Id, source.Id, Money.FromDinars(1100000m), new DateOnly(2026, 12, 3),
                "SIM-ALLOC-OVER-MVP03", "Exceeds remaining", CancellationToken,
                fileA.Id, promoter.Id, promoter.Id, "SIM-PROJECT-MVP03", "SIM-UNIT-A-MVP03"));

            // Allocation never changes the SDC balance (no new receipt is created).
            Assert.Equal(Money.FromDinars(8500000m), await sdc.GetPostedBalanceAsync(CancellationToken));
            Assert.Equal(SdcClientLedgerEntryType.Allocation, alloc1.EntryType);
            Assert.Equal(SdcClientLedgerEntryType.Allocation, alloc2.EntryType);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    // ---------------------------------------------------------------- MVP-04
    [Fact]
    public async Task MVP04_PromoterBatch_SumsExactly_AndCannotReuseAllocationsOrMixPromoters()
    {
        var path = NewDatabasePath("MVP04");
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));

            var partyRepo = new SqliteSdcClientSubledgerRepository(database);
            var promoterA = await AddPartyAsync(partyRepo, "SIM-PROMOTER-ALPHA", PartyType.Organization, clock);
            var promoterB = await AddPartyAsync(partyRepo, "SIM-PROMOTER-BETA", PartyType.Organization, clock);
            var client = await AddPartyAsync(partyRepo, "SIM-CLIENT-MVP04", PartyType.Individual, clock);
            var fileA = await AddFileAsync(database, "SIM-FILE-A-MVP04", clock);
            var fileB = await AddFileAsync(database, "SIM-FILE-B-MVP04", clock);

            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var subledger = new SdcClientSubledgerService(partyRepo, clock);

            var receipt1 = await PostAsync(sdc, LedgerDirection.Receipt, 5000000m, new DateOnly(2026, 12, 1), "SIM-REC-MVP04-1");
            var receipt2 = await PostAsync(sdc, LedgerDirection.Receipt, 2500000m, new DateOnly(2026, 12, 1), "SIM-REC-MVP04-2");
            var alloc1 = await subledger.AllocateReceiptAsync(
                client.Id, receipt1.Id, Money.FromDinars(5000000m), new DateOnly(2026, 12, 2),
                "SIM-ALLOC-MVP04-1", null, CancellationToken, fileA.Id, promoterA.Id, promoterA.Id,
                "SIM-PROJECT-MVP04", "SIM-UNIT-A");
            var alloc2 = await subledger.AllocateReceiptAsync(
                client.Id, receipt2.Id, Money.FromDinars(2500000m), new DateOnly(2026, 12, 2),
                "SIM-ALLOC-MVP04-2", null, CancellationToken, fileB.Id, promoterA.Id, promoterA.Id,
                "SIM-PROJECT-MVP04", "SIM-UNIT-B");

            var eligibility = new PromoterPaymentEligibilityService(
                new SqlitePromoterPaymentEligibilityRepository(database));
            var batchService = new PromoterPaymentBatchService(
                eligibility, new SqlitePromoterPaymentBatchRepository(database));
            var chequeService = new PromoterPaymentChequeService(
                batchService, new SqlitePromoterPaymentChequeRepository(database));

            var draft = await batchService.CreateDraftAsync(
                promoterA.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            Assert.Equal(2, draft.Lines.Count);
            Assert.Equal(promoterA.Id, draft.PromoterPartyId);

            var approved = await batchService.ApproveAsync(draft.Id, CancellationToken);
            Assert.Equal(Money.FromDinars(7500000m).Centimes, approved.TotalAmountCentimes);

            var cheque = await chequeService.IssueAsync(
                approved.Id, "SIM-PROMOTER-CHQ-MVP04", new DateOnly(2026, 12, 5), CancellationToken);
            Assert.Equal(Money.FromDinars(7500000m).Centimes, cheque.AmountCentimes);

            var report = await chequeService.GetReportAsync(approved.Id, CancellationToken);
            Assert.Equal(2, report.Lines.Count);
            Assert.Equal(report.TotalAmountCentimes, cheque.AmountCentimes);
            Assert.Equal(
                report.TotalAmountCentimes,
                report.Lines.Aggregate(0L, (sum, line) => checked(sum + line.ProposedAmountCentimes)));

            // Reusing the approved allocations in a second batch is impossible:
            // they are reserved, so a fresh draft cannot contain them.
            var freshReceipt = await PostAsync(sdc, LedgerDirection.Receipt, 60000m, new DateOnly(2026, 12, 3), "SIM-REC-MVP04-3");
            await subledger.AllocateReceiptAsync(
                client.Id, freshReceipt.Id, Money.FromDinars(60000m), new DateOnly(2026, 12, 3),
                "SIM-ALLOC-MVP04-3", null, CancellationToken, fileA.Id, promoterA.Id, promoterA.Id,
                "SIM-PROJECT-MVP04", "SIM-UNIT-A");
            var secondDraft = await batchService.CreateDraftAsync(
                promoterA.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            Assert.DoesNotContain(secondDraft.Lines, line => line.AllocationEntryId == alloc1.Id);
            Assert.DoesNotContain(secondDraft.Lines, line => line.AllocationEntryId == alloc2.Id);

            // A different promoter's batch can never mix promoter A's allocations.
            var receiptB = await PostAsync(sdc, LedgerDirection.Receipt, 40000m, new DateOnly(2026, 12, 3), "SIM-REC-MVP04-B");
            await subledger.AllocateReceiptAsync(
                client.Id, receiptB.Id, Money.FromDinars(40000m), new DateOnly(2026, 12, 3),
                "SIM-ALLOC-MVP04-B", null, CancellationToken, fileB.Id, promoterB.Id, promoterB.Id,
                "SIM-PROJECT-MVP04", "SIM-UNIT-B");
            var draftB = await batchService.CreateDraftAsync(
                promoterB.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            Assert.Equal(promoterB.Id, draftB.PromoterPartyId);
            Assert.DoesNotContain(draftB.Lines, line => line.AllocationEntryId == alloc1.Id);
            Assert.DoesNotContain(draftB.Lines, line => line.AllocationEntryId == alloc2.Id);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    // ---------------------------------------------------------------- MVP-05
    [Fact]
    public async Task MVP05_DepositWithDocumentedTax_SplitsExactlyIntoTaxPlusNet()
    {
        var path = NewDatabasePath("MVP05");
        try
        {
            (Money Original, Money Tax, Money Net) result = await PrepareDepositAsync(path, taxDebt: 1000000m, docRef: "SIM-TAX-DOC-MVP05");
            Assert.Equal(Money.FromDinars(10000000m), result.Original);
            Assert.Equal(Money.FromDinars(1000000m), result.Tax);
            Assert.Equal(Money.FromDinars(9000000m), result.Net);
            Assert.Equal(result.Original.Centimes, checked(result.Tax.Centimes + result.Net.Centimes));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    // ---------------------------------------------------------------- MVP-06
    [Fact]
    public async Task MVP06_DepositWithoutTaxDebt_CreatesOnlyOneNetCheque()
    {
        var path = NewDatabasePath("MVP06");
        try
        {
            var (settlement, cheques) = await PrepareDepositWithChequesAsync(
                path, taxDebt: 0m, docRef: "SIM-TAX-DOC-MVP06");
            Assert.Equal(Money.Zero, settlement.TaxAmount);
            Assert.Equal(Money.FromDinars(10000000m), settlement.NetAmount);
            var cheque = Assert.Single(cheques);
            Assert.Equal(DepositSettlementChequeType.Net, cheque.ChequeType);
            Assert.Equal(Money.FromDinars(10000000m), cheque.Amount);
            Assert.DoesNotContain(cheques, item => item.ChequeType == DepositSettlementChequeType.Tax);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    // ---------------------------------------------------------------- MVP-07
    [Fact]
    public async Task MVP07_SettlementIsBlocked_UntilTaxDocumentExists()
    {
        var path = NewDatabasePath("MVP07");
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
            var (depositService, settlementService, deposit) = await RegisterPlainDepositAsync(
                database, clock, 3200000m, "SIM-DEP-MVP07");

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                settlementService.PrepareAsync(deposit.Id, CancellationToken));

            var stored = await depositService.GetAsync(deposit.Id, CancellationToken);
            Assert.NotNull(stored);
            Assert.NotEqual(OfficeDepositStatus.SettlementPrepared, stored.Status);
            Assert.NotEqual(OfficeDepositStatus.Settled, stored.Status);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    // ---------------------------------------------------------------- MVP-08
    [Fact]
    public async Task MVP08_ChequeCancelledBeforeClearing_CreatesNoPayment_AndReturnRestoresViaReversalReceipt()
    {
        var path = NewDatabasePath("MVP08");
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));

            var partyRepo = new SqliteSdcClientSubledgerRepository(database);
            var promoter = await AddPartyAsync(partyRepo, "SIM-PROMOTER-MVP08", PartyType.Organization, clock);
            var client = await AddPartyAsync(partyRepo, "SIM-CLIENT-MVP08", PartyType.Individual, clock);
            var file = await AddFileAsync(database, "SIM-FILE-MVP08", clock);
            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var subledger = new SdcClientSubledgerService(partyRepo, clock);

            var eligibility = new PromoterPaymentEligibilityService(
                new SqlitePromoterPaymentEligibilityRepository(database));
            var batchService = new PromoterPaymentBatchService(
                eligibility, new SqlitePromoterPaymentBatchRepository(database));
            var chequeService = new PromoterPaymentChequeService(
                batchService, new SqlitePromoterPaymentChequeRepository(database));

            // --- FIN-08: cancel a delivered cheque before any clearing proof.
            var receipt1 = await PostAsync(sdc, LedgerDirection.Receipt, 2000000m, new DateOnly(2026, 12, 1), "SIM-REC-MVP08-1");
            await subledger.AllocateReceiptAsync(
                client.Id, receipt1.Id, Money.FromDinars(2000000m), new DateOnly(2026, 12, 2),
                "SIM-ALLOC-MVP08-1", null, CancellationToken, file.Id, promoter.Id, promoter.Id,
                "SIM-PROJECT-MVP08", "SIM-UNIT-01");
            var draft1 = await batchService.CreateDraftAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            var approved1 = await batchService.ApproveAsync(draft1.Id, CancellationToken);
            var cheque1 = await chequeService.IssueAsync(
                approved1.Id, "SIM-CHQ-MVP08-CANCEL", new DateOnly(2026, 12, 3), CancellationToken);
            Assert.Equal(Money.FromDinars(2000000m).Centimes, cheque1.AmountCentimes);

            // Cancel straight from Issued (before any clearing proof exists).
            var balanceBeforeCancel = await sdc.GetPostedBalanceAsync(CancellationToken);
            await chequeService.RecordLifecycleEventAsync(
                approved1.Id, PromoterPaymentChequeEventType.Cancelled,
                null, "SIM-CANCEL-REASON-MVP08", null, CancellationToken);
            var cancelled = await chequeService.GetLifecycleAsync(approved1.Id, CancellationToken);
            Assert.NotNull(cancelled);
            Assert.Equal(PromoterPaymentChequeStatus.Cancelled, cancelled.Status);
            // Issuing/delivering a cheque never posts a disbursement by itself.
            Assert.Equal(balanceBeforeCancel, await sdc.GetPostedBalanceAsync(CancellationToken));

            // --- FIN-09: cleared cheque, then the funds come back via a linked reversal receipt.
            var receipt2 = await PostAsync(sdc, LedgerDirection.Receipt, 2000000m, new DateOnly(2026, 12, 1), "SIM-REC-MVP08-2");
            await subledger.AllocateReceiptAsync(
                client.Id, receipt2.Id, Money.FromDinars(2000000m), new DateOnly(2026, 12, 2),
                "SIM-ALLOC-MVP08-2", null, CancellationToken, file.Id, promoter.Id, promoter.Id,
                "SIM-PROJECT-MVP08", "SIM-UNIT-01");
            var draft2 = await batchService.CreateDraftAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            var approved2 = await batchService.ApproveAsync(draft2.Id, CancellationToken);
            await chequeService.IssueAsync(
                approved2.Id, "SIM-CHQ-MVP08-CLEARED", new DateOnly(2026, 12, 3), CancellationToken);
            await chequeService.RecordLifecycleEventAsync(
                approved2.Id, PromoterPaymentChequeEventType.Delivered,
                "SIM-DELIVERY-MVP08-2", null, null, CancellationToken);

            var disbursement = await PostAsync(sdc, LedgerDirection.Disbursement, 2000000m, new DateOnly(2026, 12, 4), "SIM-DISB-MVP08");
            var balanceAfterClear = await sdc.GetPostedBalanceAsync(CancellationToken);
            await chequeService.RecordLifecycleEventAsync(
                approved2.Id, PromoterPaymentChequeEventType.Cleared,
                "SIM-CLEARING-MVP08", null, disbursement.Id, CancellationToken);

            // The original disbursement is never edited or deleted (append-only).
            var sdcRepo = new SqliteSdcLedgerRepository(database);
            var reread = await sdcRepo.GetByIdAsync(disbursement.Id, CancellationToken);
            Assert.NotNull(reread);
            Assert.Equal(LedgerEntryStatus.Posted, reread.Status);
            Assert.Equal(Money.FromDinars(2000000m), reread.Amount);

            // Funds returned: a linked receipt restores the balance; the original stays.
            var returnReceipt = await PostAsync(sdc, LedgerDirection.Receipt, 2000000m, new DateOnly(2026, 12, 5), "SIM-RETURN-MVP08");
            Assert.Equal(balanceAfterClear + Money.FromDinars(2000000m), await sdc.GetPostedBalanceAsync(CancellationToken));
            Assert.NotEqual(disbursement.Id, returnReceipt.Id);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    // ---------------------------------------------------------------- MVP-09
    [Fact]
    public async Task MVP09_PromoterReportTotal_AlwaysEqualsTheIssuedChequeAmount()
    {
        var path = NewDatabasePath("MVP09");
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));

            var partyRepo = new SqliteSdcClientSubledgerRepository(database);
            var promoter = await AddPartyAsync(partyRepo, "SIM-PROMOTER-MVP09", PartyType.Organization, clock);
            var client = await AddPartyAsync(partyRepo, "SIM-CLIENT-MVP09", PartyType.Individual, clock);
            var file = await AddFileAsync(database, "SIM-FILE-MVP09", clock);
            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var subledger = new SdcClientSubledgerService(partyRepo, clock);

            var eligibility = new PromoterPaymentEligibilityService(
                new SqlitePromoterPaymentEligibilityRepository(database));
            var batchService = new PromoterPaymentBatchService(
                eligibility, new SqlitePromoterPaymentBatchRepository(database));
            var chequeService = new PromoterPaymentChequeService(
                batchService, new SqlitePromoterPaymentChequeRepository(database));

            var receipt = await PostAsync(sdc, LedgerDirection.Receipt, 7500000m, new DateOnly(2026, 12, 1), "SIM-REC-MVP09");
            await subledger.AllocateReceiptAsync(
                client.Id, receipt.Id, Money.FromDinars(7500000m), new DateOnly(2026, 12, 2),
                "SIM-ALLOC-MVP09", null, CancellationToken, file.Id, promoter.Id, promoter.Id,
                "SIM-PROJECT-MVP09", "SIM-UNIT-01");

            var draft = await batchService.CreateDraftAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);

            // Issuing before approval is rejected.
            await Assert.ThrowsAsync<InvalidOperationException>(() => chequeService.IssueAsync(
                draft.Id, "SIM-CHQ-MVP09", new DateOnly(2026, 12, 5), CancellationToken));

            var approved = await batchService.ApproveAsync(draft.Id, CancellationToken);
            var cheque = await chequeService.IssueAsync(
                approved.Id, "SIM-CHQ-MVP09", new DateOnly(2026, 12, 5), CancellationToken);
            var report = await chequeService.GetReportAsync(approved.Id, CancellationToken);

            Assert.Equal(approved.TotalAmountCentimes, report.TotalAmountCentimes);
            Assert.Equal(report.TotalAmountCentimes, cheque.AmountCentimes);
            Assert.Equal(
                report.TotalAmountCentimes,
                report.Lines.Aggregate(0L, (sum, line) => checked(sum + line.ProposedAmountCentimes)));

            // Tampering with the stored cheque amount is rejected by the database.
            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            using (var tamper = connection.CreateCommand())
            {
                tamper.CommandText = "UPDATE promoter_payment_cheques SET amount_centimes = amount_centimes + 1;";
                Assert.Throws<SqliteException>(() => tamper.ExecuteNonQuery());
            }

            var reread = await chequeService.GetReportAsync(approved.Id, CancellationToken);
            Assert.Equal(report.TotalAmountCentimes, reread.TotalAmountCentimes);
            Assert.Equal(report.Cheque.ChequeNumber, reread.Cheque.ChequeNumber);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    // ---------------------------------------------------------------- MVP-10
    [Fact]
    public async Task MVP10_PostedLedgerIsAppendOnly_AndCorrectionsLinkBackWithoutEditingHistory()
    {
        var path = NewDatabasePath("MVP10");
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));

            var partyRepo = new SqliteSdcClientSubledgerRepository(database);
            var client = await AddPartyAsync(partyRepo, "SIM-CLIENT-MVP10", PartyType.Individual, clock);
            var promoter = await AddPartyAsync(partyRepo, "SIM-PROMOTER-MVP10", PartyType.Organization, clock);
            var file = await AddFileAsync(database, "SIM-FILE-MVP10", clock);

            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var subledger = new SdcClientSubledgerService(partyRepo, clock);
            var receipt = await PostAsync(sdc, LedgerDirection.Receipt, 100000m, new DateOnly(2026, 12, 1), "SIM-REC-MVP10");
            var allocation = await subledger.AllocateReceiptAsync(
                client.Id, receipt.Id, Money.FromDinars(60000m), new DateOnly(2026, 12, 2),
                "SIM-ALLOC-MVP10", null, CancellationToken, file.Id, promoter.Id, promoter.Id,
                "SIM-PROJECT-MVP10", "SIM-UNIT-01");

            // Append-only correction: a linked reversal with a reason; the original is untouched.
            var correction = await subledger.CorrectEntryAsync(
                allocation.Id, Money.FromDinars(10000m), new DateOnly(2026, 12, 3),
                "SIM-CORRECTION-REASON-MVP10", CancellationToken);
            Assert.Equal(SdcClientLedgerEntryType.Correction, correction.EntryType);
            Assert.Equal(allocation.Id, correction.ReversesEntryId);

            var rereadOriginal = await partyRepo.GetClientLedgerEntryAsync(allocation.Id, CancellationToken);
            Assert.NotNull(rereadOriginal);
            Assert.Equal(Money.FromDinars(60000m), rereadOriginal.Amount);
            Assert.Equal(SdcClientLedgerEntryType.Allocation, rereadOriginal.EntryType);

            // NEG-09: posted treasury entries can neither be mutated nor deleted.
            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            {
                using (var mutate = connection.CreateCommand())
                {
                    mutate.CommandText = "UPDATE ledger_entries SET amount_centimes = amount_centimes + 1;";
                    Assert.Throws<SqliteException>(() => mutate.ExecuteNonQuery());
                }

                using (var delete = connection.CreateCommand())
                {
                    delete.CommandText = "DELETE FROM ledger_entries;";
                    Assert.Throws<SqliteException>(() => delete.ExecuteNonQuery());
                }
            }

            var balanceAfterTamperAttempts = await sdc.GetPostedBalanceAsync(CancellationToken);
            Assert.Equal(Money.FromDinars(100000m), balanceAfterTamperAttempts);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    // ---------------------------------------------------------------- MVP-11
    [Fact]
    public async Task MVP11_TreasuryGuards_RejectOverdrafts_AndDuplicateOperations()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), "ComptaOPN-MVP11-Guard-Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rootDir);
        try
        {
            var dbPath = Path.Combine(rootDir, "office.db");
            var backupDir = Path.Combine(rootDir, "backups");
            using var vault = new WorkspaceVaultManager(dbPath, backupDir);
            var (_, runtime) = await vault.InitOrUnlockAsync(
                "Synthetic-MVP11-Passphrase-2026", requireNewDatabase: true, CancellationToken);

            // Empty account: every disbursement is an overdraft.
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                TreasuryOperationGuard.EnsureDisbursementCoveredAsync(
                    runtime, TreasuryAccountCode.SDC, Money.FromDinars(100m), CancellationToken));

            var receipt = await runtime.SdcLedger.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(500m), new DateOnly(2026, 12, 1),
                "SIM-MVP11-RECEIPT", null, CancellationToken);
            await runtime.SdcLedger.PostAsync(receipt.Id, "SIM-MVP11-EVIDENCE", CancellationToken);

            // 400 ≤ 500 → allowed; 600 > 500 → rejected.
            await TreasuryOperationGuard.EnsureDisbursementCoveredAsync(
                runtime, TreasuryAccountCode.SDC, Money.FromDinars(400m), CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                TreasuryOperationGuard.EnsureDisbursementCoveredAsync(
                    runtime, TreasuryAccountCode.SDC, Money.FromDinars(600m), CancellationToken));

            // Duplicate operation (same direction + amount + date + reference) is rejected.
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                TreasuryOperationGuard.EnsureNoDuplicateOperationAsync(
                    runtime, TreasuryAccountCode.SDC, LedgerDirection.Receipt,
                    Money.FromDinars(500m), new DateOnly(2026, 12, 1), "SIM-MVP11-RECEIPT",
                    CancellationToken));

            // Same amount/date with a different reference is a distinct operation.
            await TreasuryOperationGuard.EnsureNoDuplicateOperationAsync(
                runtime, TreasuryAccountCode.SDC, LedgerDirection.Receipt,
                Money.FromDinars(500m), new DateOnly(2026, 12, 1), "SIM-MVP11-OTHER-REF",
                CancellationToken);

            // OPN guards are independent from SDC.
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                TreasuryOperationGuard.EnsureDisbursementCoveredAsync(
                    runtime, TreasuryAccountCode.OPN, Money.FromDinars(1m), CancellationToken));
        }
        finally
        {
            if (Directory.Exists(rootDir))
                Directory.Delete(rootDir, recursive: true);
        }
    }

    // ---------------------------------------------------------------- MVP-12
    [Fact]
    public async Task MVP12_EncryptedBackupRestore_Rekey_AndAppendOnlyAuditLog()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), "ComptaOPN-MVP12-Vault-Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rootDir);
        const string passphraseA = "Synthetic-MVP12-Passphrase-A";
        const string passphraseB = "Synthetic-MVP12-Passphrase-B";
        try
        {
            var dbPath = Path.Combine(rootDir, "office.db");
            var backupDir = Path.Combine(rootDir, "backups");
            using var vault = new WorkspaceVaultManager(dbPath, backupDir);
            var (token, runtime) = await vault.InitOrUnlockAsync(
                passphraseA, requireNewDatabase: true, CancellationToken);

            // Office profile (printable header metadata) roundtrip + snapshot exposure.
            await runtime.OfficeProfiles.UpsertAsync(
                new OfficeProfileData("SIM-NOTARY-OFFICE", "SIM-NOTARY-NAME", "SIM-ADDRESS", "SIM-WILAYA", "SIM-TAX-ID"),
                runtime.Clock.UtcNow.ToUnixTimeMilliseconds(), CancellationToken);
            var profile = await runtime.OfficeProfiles.GetAsync(CancellationToken);
            Assert.NotNull(profile);
            Assert.Equal("SIM-NOTARY-OFFICE", profile.OfficeName);
            var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, CancellationToken);
            Assert.Equal("SIM-NOTARY-OFFICE", snapshot.OfficeProfile.OfficeName);
            Assert.Equal("SIM-WILAYA", snapshot.OfficeProfile.Wilaya);

            // Chronological operations audit log (append-only).
            await runtime.AuditLog.AppendAsync(new AuditLogEntryData(
                Guid.NewGuid(), 1000L, "test.first", null, null, null, "Success", 200), CancellationToken);
            await runtime.AuditLog.AppendAsync(new AuditLogEntryData(
                Guid.NewGuid(), 2000L, "test.second", null, null, null, "Success", 200), CancellationToken);
            var entries = await runtime.AuditLog.ListAsync(50, CancellationToken);
            Assert.Equal(2, entries.Count);
            Assert.Equal("test.second", entries[0].Action);
            Assert.Equal("test.first", entries[1].Action);

            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(dbPath, passphraseA))
            {
                using (var update = connection.CreateCommand())
                {
                    update.CommandText = "UPDATE audit_log SET action = 'tampered';";
                    Assert.Throws<SqliteException>(() => update.ExecuteNonQuery());
                }

                using (var delete = connection.CreateCommand())
                {
                    delete.CommandText = "DELETE FROM audit_log;";
                    Assert.Throws<SqliteException>(() => delete.ExecuteNonQuery());
                }
            }

            // Encrypted backup → restore keeps the data intact.
            var exported = await vault.ExportBackupAsync(CancellationToken);
            Assert.Equal(64, exported.Sha256.Length);
            await vault.LockAsync(CancellationToken);
            var (restoredToken, _, restoredRuntime) = await vault.RestoreFromBase64Async(
                passphraseA, exported.Base64Content, CancellationToken);
            Assert.True(vault.ValidateSessionToken(restoredToken));
            var restoredProfile = await restoredRuntime.OfficeProfiles.GetAsync(CancellationToken);
            Assert.NotNull(restoredProfile);
            Assert.Equal("SIM-NOTARY-OFFICE", restoredProfile.OfficeName);
            var restoredAudit = await restoredRuntime.AuditLog.ListAsync(50, CancellationToken);
            Assert.Equal(2, restoredAudit.Count);

            // Passphrase rekey: new key opens, old key is rejected.
            await vault.RekeyAsync(passphraseA, passphraseB, CancellationToken);
            await vault.LockAsync(CancellationToken);
            await Assert.ThrowsAsync<SqliteException>(() =>
                vault.InitOrUnlockAsync(passphraseA, requireNewDatabase: false, CancellationToken));
            var (rekeyedToken, reopenedRuntime) = await vault.InitOrUnlockAsync(
                passphraseB, requireNewDatabase: false, CancellationToken);
            Assert.True(vault.ValidateSessionToken(rekeyedToken));
            var afterRekey = await reopenedRuntime.OfficeProfiles.GetAsync(CancellationToken);
            Assert.NotNull(afterRekey);
            Assert.Equal("SIM-NOTARY-OFFICE", afterRekey.OfficeName);

            _ = token;
        }
        finally
        {
            if (Directory.Exists(rootDir))
                Directory.Delete(rootDir, recursive: true);
        }
    }

    // --------------------------------------------------------------- helpers

    private static async Task<LedgerEntry> PostAsync(
        OpnLedgerService ledger,
        LedgerDirection direction,
        decimal amount,
        DateOnly occurredOn,
        string reference)
    {
        var entry = await ledger.RegisterPendingAsync(
            direction, Money.FromDinars(amount), occurredOn, reference, null, CancellationToken);
        return await ledger.PostAsync(entry.Id, reference + "-EVIDENCE", CancellationToken);
    }

    private static async Task<LedgerEntry> PostAsync(
        SdcLedgerService ledger,
        LedgerDirection direction,
        decimal amount,
        DateOnly occurredOn,
        string reference)
    {
        var entry = await ledger.RegisterPendingAsync(
            direction, Money.FromDinars(amount), occurredOn, reference, null, CancellationToken);
        return await ledger.PostAsync(entry.Id, reference + "-EVIDENCE", CancellationToken);
    }

    private static async Task<Party> AddPartyAsync(
        SqliteSdcClientSubledgerRepository repository,
        string name,
        PartyType partyType,
        FixedClock clock)
    {
        var party = Party.Create(name, partyType, null, clock.UtcNow);
        await repository.AddPartyAsync(party, CancellationToken);
        return party;
    }

    private static async Task<OfficeFile> AddFileAsync(
        SqliteOfficeDatabase database,
        string reference,
        FixedClock clock)
    {
        var file = OfficeFile.Create(reference, "Synthetic MVP acceptance file",
            new DateOnly(2026, 12, 1), clock.UtcNow);
        await new SqliteOfficeFileRepository(database).AddAsync(file, CancellationToken);
        return file;
    }

    private static async Task<(OfficeDepositService Deposits, DepositSettlementService Settlements, OfficeDeposit Deposit)>
        RegisterPlainDepositAsync(SqliteOfficeDatabase database, FixedClock clock, decimal amount, string reference)
    {
        var partyRepo = new SqliteSdcClientSubledgerRepository(database);
        var depositor = await AddPartyAsync(partyRepo, "SIM-DEPOSITOR-" + reference, PartyType.Individual, clock);
        var rightsHolder = await AddPartyAsync(partyRepo, "SIM-RIGHTS-" + reference, PartyType.Individual, clock);
        var file = await AddFileAsync(database, "SIM-FILE-" + reference, clock);

        var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
        var source = await PostAsync(sdc, LedgerDirection.Receipt, amount, new DateOnly(2026, 12, 1), reference + "-SRC");

        var depositRepo = new SqliteOfficeDepositRepository(database);
        var depositService = new OfficeDepositService(depositRepo, clock);
        var verificationRepo = new SqliteTaxVerificationRepository(database);
        var settlementRepo = new SqliteDepositSettlementRepository(database);
        var settlementService = new DepositSettlementService(depositRepo, verificationRepo, settlementRepo, clock);

        var deposit = await depositService.RegisterDepositAsync(
            TreasuryAccountCode.SDC, file.Id, depositor.Id, rightsHolder.Id, null,
            Money.FromDinars(amount), new DateOnly(2026, 12, 1), reference, null,
            CancellationToken, source.Id);
        return (depositService, settlementService, deposit);
    }

    private static async Task<(DepositSettlement Settlement, IReadOnlyList<DepositSettlementCheque> Cheques)>
        PrepareDepositWithChequesAsync(string path, decimal taxDebt, string docRef)
    {
        var database = new SqliteOfficeDatabase(path, Key);
        try
        {
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
            var (depositService, settlementService, deposit) = await RegisterPlainDepositAsync(
                database, clock, 10000000m, "SIM-DEP-" + docRef);

            if (taxDebt > 0m)
            {
                var partyRepo = new SqliteSdcClientSubledgerRepository(database);
                var taxOffice = await AddPartyAsync(partyRepo, "SIM-TAXOFFICE-" + docRef, PartyType.Organization, clock);
                var taxService = new TaxVerificationService(
                    new SqliteOfficeDepositRepository(database),
                    new SqliteTaxVerificationRepository(database),
                    clock);
                await taxService.RegisterAsync(
                    deposit.Id, docRef, new DateOnly(2026, 12, 1), taxOffice.Id,
                    Money.FromDinars(taxDebt), null, CancellationToken);
            }
            else
            {
                // Zero-debt case still requires a reviewed document (FIN-06).
                var partyRepo = new SqliteSdcClientSubledgerRepository(database);
                var taxOffice = await AddPartyAsync(partyRepo, "SIM-TAXOFFICE-" + docRef, PartyType.Organization, clock);
                var taxService = new TaxVerificationService(
                    new SqliteOfficeDepositRepository(database),
                    new SqliteTaxVerificationRepository(database),
                    clock);
                await taxService.RegisterAsync(
                    deposit.Id, docRef, new DateOnly(2026, 12, 1), taxOffice.Id,
                    Money.Zero, null, CancellationToken);
            }

            var settlement = await settlementService.PrepareAsync(deposit.Id, CancellationToken);
            var settlementRepository = new SqliteDepositSettlementRepository(database);
            var cheques = await settlementRepository.ListChequesAsync(settlement.Id, CancellationToken);
            return (settlement, cheques);
        }
        finally
        {
            database.Dispose();
        }
    }

    private static async Task<(Money Original, Money Tax, Money Net)> PrepareDepositAsync(
        string path, decimal taxDebt, string docRef)
    {
        var (settlement, _) = await PrepareDepositWithChequesAsync(path, taxDebt, docRef);
        return (settlement.OriginalAmount, settlement.TaxAmount, settlement.NetAmount);
    }

    private static string NewDatabasePath(string scenario) =>
        Path.Combine(Path.GetTempPath(), "ComptaOPN-MVP-Acceptance-Tests", scenario, Guid.NewGuid().ToString("N"), "office.db");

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

        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }
}
