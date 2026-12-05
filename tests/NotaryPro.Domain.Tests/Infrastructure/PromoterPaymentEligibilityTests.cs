using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class PromoterPaymentEligibilityTests
{
    private const string Key = "Synthetic-Only-Promoter-Eligibility-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ExtractsCollectedBankLoanAndClientAllocations_NetsCorrections_AndFiltersByPeriodAndPromoter()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var parties = new SqliteSdcClientSubledgerRepository(database);
            var bank = await AddPartyAsync(parties, "Synthetic Candidate Bank", PartyType.Organization, clock);
            var borrower = await AddPartyAsync(parties, "Synthetic Candidate Borrower", PartyType.Individual, clock);
            var promoter = await AddPartyAsync(parties, "Synthetic Candidate Promoter", PartyType.Organization, clock);
            var otherPromoter = await AddPartyAsync(parties, "Synthetic Other Promoter", PartyType.Organization, clock);
            var file = await AddFileAsync(database, "SYN-ELIGIBILITY-FILE-001", clock);

            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var incomingCheques = new IncomingLoanChequeService(
                new SqliteIncomingLoanChequeRepository(database), clock);
            var subledger = new SdcClientSubledgerService(parties, clock);
            var collectedCheque = await incomingCheques.RegisterAsync(
                bank.Id, "SYN-ELIGIBILITY-CHQ-001", new DateOnly(2026, 11, 30),
                Money.FromDinars(100000m), Money.FromDinars(80000m), Money.FromDinars(80000m),
                borrower.Id, file.Id, promoter.Id,
                "SYN-ELIGIBILITY-LOAN-001", "SYN-PROJECT-ELIG-01", "SYN-UNIT-ELIG-01",
                "SYN-ELIGIBILITY-RECEIVED-001", CancellationToken);
            await incomingCheques.RecordEventAsync(
                collectedCheque.Id, IncomingLoanChequeEventType.Deposited,
                "SYN-ELIGIBILITY-DEPOSITED-001", null, null, CancellationToken);
            await incomingCheques.RecordEventAsync(
                collectedCheque.Id, IncomingLoanChequeEventType.PendingCollection,
                "SYN-ELIGIBILITY-PENDING-001", null, null, CancellationToken);
            var bankReceipt = await RegisterAndPostAsync(
                sdc, 80000m, "SYN-ELIGIBILITY-BANK-CREDIT-001");
            await incomingCheques.RecordEventAsync(
                collectedCheque.Id, IncomingLoanChequeEventType.Collected,
                "SYN-ELIGIBILITY-COLLECTED-001", null, bankReceipt.Id, CancellationToken);

            var bankAllocation = await subledger.AllocateReceiptAsync(
                borrower.Id, bankReceipt.Id, Money.FromDinars(60000m),
                new DateOnly(2026, 12, 2), "SYN-ELIGIBILITY-BANK-ALLOC-001", null,
                CancellationToken, file.Id, promoter.Id, null,
                "SYN-PROJECT-ELIG-01", "SYN-UNIT-ELIG-01");
            await subledger.CorrectEntryAsync(
                bankAllocation.Id, Money.FromDinars(10000m),
                new DateOnly(2026, 12, 3), "Synthetic eligibility correction", CancellationToken);

            var clientReceipt = await RegisterAndPostAsync(
                sdc, 50000m, "SYN-ELIGIBILITY-CLIENT-CREDIT-001");
            await subledger.AllocateReceiptAsync(
                borrower.Id, clientReceipt.Id, Money.FromDinars(20000m),
                new DateOnly(2026, 12, 4), "SYN-ELIGIBILITY-CLIENT-ALLOC-001", null,
                CancellationToken, file.Id, promoter.Id, null,
                "SYN-PROJECT-ELIG-01", "SYN-UNIT-ELIG-01");

            var otherPromoterReceipt = await RegisterAndPostAsync(
                sdc, 40000m, "SYN-ELIGIBILITY-OTHER-PROMOTER-CREDIT-001");
            await subledger.AllocateReceiptAsync(
                borrower.Id, otherPromoterReceipt.Id, Money.FromDinars(30000m),
                new DateOnly(2026, 12, 4), "SYN-ELIGIBILITY-OTHER-PROMOTER-ALLOC-001", null,
                CancellationToken, file.Id, otherPromoter.Id, null,
                "SYN-PROJECT-ELIG-01", "SYN-UNIT-ELIG-01");

            var outsidePeriodReceipt = await RegisterAndPostAsync(
                sdc, 20000m, "SYN-ELIGIBILITY-OUTSIDE-CREDIT-001");
            await subledger.AllocateReceiptAsync(
                borrower.Id, outsidePeriodReceipt.Id, Money.FromDinars(15000m),
                new DateOnly(2026, 12, 10), "SYN-ELIGIBILITY-OUTSIDE-ALLOC-001", null,
                CancellationToken, file.Id, promoter.Id, null,
                "SYN-PROJECT-ELIG-01", "SYN-UNIT-ELIG-01");

            var repository = new SqlitePromoterPaymentEligibilityRepository(database);
            var result = await repository.GetCandidatesAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);

            Assert.Equal(promoter.Id, result.PromoterPartyId);
            Assert.Equal(Money.FromDinars(70000m), result.TotalEligibleAmount);
            Assert.Equal(2, result.EligibleCandidates.Count);
            var bankCandidate = Assert.Single(result.EligibleCandidates,
                item => item.SourceType == PromoterPaymentCandidateSourceType.BankLoanAllocation);
            var clientCandidate = Assert.Single(result.EligibleCandidates,
                item => item.SourceType == PromoterPaymentCandidateSourceType.ClientReceiptAllocation);

            Assert.Equal(bankAllocation.Id, bankCandidate.Id);
            Assert.Equal(Money.FromDinars(60000m), bankCandidate.OriginalAllocatedAmount);
            Assert.Equal(Money.FromDinars(10000m), bankCandidate.CorrectedAmount);
            Assert.Equal(Money.FromDinars(50000m), bankCandidate.EligibleAmount);
            Assert.Equal("SYN-ELIGIBILITY-CHQ-001 | SYN-ELIGIBILITY-LOAN-001", bankCandidate.FundingReference);
            Assert.Equal("Synthetic Candidate Bank", bankCandidate.FundingPartyName);
            Assert.Equal(borrower.Id, bankCandidate.ClientPartyId);
            Assert.Equal(file.Id, bankCandidate.OfficeFileId);
            Assert.Equal("SYN-PROJECT-ELIG-01", bankCandidate.ProjectReference);
            Assert.Equal("SYN-UNIT-ELIG-01", bankCandidate.PropertyUnitReference);

            Assert.Equal(clientCandidate.SourceLedgerEntryId, clientReceipt.Id);
            Assert.Equal(PromoterPaymentCandidateSourceType.ClientReceiptAllocation, clientCandidate.SourceType);
            Assert.Equal(Money.FromDinars(20000m), clientCandidate.EligibleAmount);
            Assert.Empty(result.BlockedItems);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task BankLoanAllocation_WithMismatchedPromoter_IsBlockedInsteadOfCounted()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var parties = new SqliteSdcClientSubledgerRepository(database);
            var bank = await AddPartyAsync(parties, "Synthetic Mismatch Bank", PartyType.Organization, clock);
            var borrower = await AddPartyAsync(parties, "Synthetic Mismatch Borrower", PartyType.Individual, clock);
            var actualPromoter = await AddPartyAsync(parties, "Synthetic Actual Promoter", PartyType.Organization, clock);
            var requestedPromoter = await AddPartyAsync(parties, "Synthetic Requested Promoter", PartyType.Organization, clock);
            var file = await AddFileAsync(database, "SYN-ELIGIBILITY-MISMATCH-FILE", clock);

            var incoming = new IncomingLoanChequeService(new SqliteIncomingLoanChequeRepository(database), clock);
            var cheque = await incoming.RegisterAsync(
                bank.Id, "SYN-MISMATCH-CHQ-001", new DateOnly(2026, 11, 30),
                Money.FromDinars(50000m), Money.FromDinars(40000m), Money.FromDinars(40000m),
                borrower.Id, file.Id, actualPromoter.Id,
                "SYN-MISMATCH-LOAN-001", "SYN-MISMATCH-PROJECT", "SYN-MISMATCH-UNIT",
                "SYN-MISMATCH-RECEIVED", CancellationToken);
            await incoming.RecordEventAsync(cheque.Id, IncomingLoanChequeEventType.Deposited,
                "SYN-MISMATCH-DEPOSITED", null, null, CancellationToken);
            await incoming.RecordEventAsync(cheque.Id, IncomingLoanChequeEventType.PendingCollection,
                "SYN-MISMATCH-PENDING", null, null, CancellationToken);

            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var receipt = await RegisterAndPostAsync(sdc, 40000m, "SYN-MISMATCH-SDC-RECEIPT");
            await incoming.RecordEventAsync(cheque.Id, IncomingLoanChequeEventType.Collected,
                "SYN-MISMATCH-COLLECTED", null, receipt.Id, CancellationToken);

            var service = new SdcClientSubledgerService(parties, clock);
            var allocation = await service.AllocateReceiptAsync(
                borrower.Id, receipt.Id, Money.FromDinars(30000m),
                new DateOnly(2026, 12, 2), "SYN-MISMATCH-ALLOC", null,
                CancellationToken, file.Id, requestedPromoter.Id, null,
                "SYN-MISMATCH-PROJECT", "SYN-MISMATCH-UNIT");
            Assert.NotEqual(Guid.Empty, allocation.Id);

            var result = await new SqlitePromoterPaymentEligibilityRepository(database)
                .GetCandidatesAsync(requestedPromoter.Id,
                    new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);

            Assert.Empty(result.EligibleCandidates);
            var blocked = Assert.Single(result.BlockedItems);
            Assert.Equal(allocation.Id, blocked.Id);
            Assert.Equal(PromoterPaymentCandidateSourceType.BankLoanAllocation, blocked.SourceType);
            Assert.Equal(Money.FromDinars(30000m), blocked.Amount);
            Assert.Contains("المرقي", blocked.Reason);
            Assert.Equal(Money.Zero, result.TotalEligibleAmount);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task ActiveAllocationHold_IsNotCountedAsAnEligiblePromoterCandidate()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var parties = new SqliteSdcClientSubledgerRepository(database);
            var client = await AddPartyAsync(parties, "Synthetic Held Client", PartyType.Individual, clock);
            var promoter = await AddPartyAsync(parties, "Synthetic Hold Promoter", PartyType.Organization, clock);
            var file = await AddFileAsync(database, "SYN-ELIGIBILITY-HOLD-FILE", clock);
            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var receipt = await RegisterAndPostAsync(sdc, 100000m, "SYN-ELIGIBILITY-HOLD-RECEIPT");
            var subledger = new SdcClientSubledgerService(parties, clock);

            await subledger.HoldReceiptAsync(
                receipt.Id, Money.FromDinars(30000m), "Synthetic amount awaiting promoter verification", CancellationToken);
            await subledger.AllocateReceiptAsync(
                client.Id, receipt.Id, Money.FromDinars(50000m),
                new DateOnly(2026, 12, 2), "SYN-ELIGIBILITY-HOLD-ALLOC", null,
                CancellationToken, file.Id, promoter.Id, null, "SYN-HOLD-PROJECT", "SYN-HOLD-UNIT");

            var result = await new SqlitePromoterPaymentEligibilityRepository(database)
                .GetCandidatesAsync(promoter.Id,
                    new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            var candidate = Assert.Single(result.EligibleCandidates);
            Assert.Equal(Money.FromDinars(50000m), candidate.EligibleAmount);
            Assert.Equal(Money.FromDinars(50000m), result.TotalEligibleAmount);

            var availability = Assert.Single(await subledger.ListSdcSourceAvailabilityAsync(CancellationToken));
            Assert.Equal(Money.FromDinars(50000m), availability.DistributedAmount);
            Assert.Equal(Money.FromDinars(30000m), availability.HeldAmount);
            Assert.Equal(Money.FromDinars(20000m), availability.AvailableAmount);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task NetDepositForPromoter_BecomesEligibleAfterPostedSourceAndPreparedSettlement_ThenIsReservedByBatch()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var parties = new SqliteSdcClientSubledgerRepository(database);
            var depositor = await AddPartyAsync(parties, "Synthetic Net Deposit Depositor", PartyType.Individual, clock);
            var promoter = await AddPartyAsync(parties, "Synthetic Net Deposit Promoter", PartyType.Organization, clock);
            var taxOffice = await AddPartyAsync(parties, "Synthetic Eligibility Tax Office", PartyType.Organization, clock);
            var file = await AddFileAsync(database, "SYN-ELIGIBILITY-NET-DEPOSIT-FILE", clock);

            var deposits = new SqliteOfficeDepositRepository(database);
            var depositService = new OfficeDepositService(deposits, clock);
            var verificationRepository = new SqliteTaxVerificationRepository(database);
            var taxService = new TaxVerificationService(deposits, verificationRepository, clock);
            var settlementService = new DepositSettlementService(
                deposits, verificationRepository,
                new SqliteDepositSettlementRepository(database), clock);
            var sdcLedger = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var sourceReceipt = await sdcLedger.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(80000m),
                new DateOnly(2026, 12, 2), "SYN-ELIGIBILITY-NET-DEPOSIT-SOURCE", null, CancellationToken);
            await sdcLedger.PostAsync(
                sourceReceipt.Id, "SYN-ELIGIBILITY-NET-DEPOSIT-SOURCE-EVIDENCE", CancellationToken);

            var subledger = new SdcClientSubledgerService(parties, clock);
            var deposit = await depositService.RegisterDepositAsync(
                TreasuryAccountCode.SDC, file.Id, depositor.Id, promoter.Id, promoter.Id,
                Money.FromDinars(80000m), new DateOnly(2026, 12, 2),
                "SYN-ELIGIBILITY-NET-DEPOSIT-001", "Synthetic deposit with net balance",
                CancellationToken, sourceReceipt.Id);
            var allocationAfterDeposit = await Assert.ThrowsAsync<DbUpdateException>(() =>
                subledger.AllocateReceiptAsync(
                    depositor.Id, sourceReceipt.Id, Money.FromDinars(10000m),
                    new DateOnly(2026, 12, 2), "SYN-ELIGIBILITY-NET-DEPOSIT-ALLOCATION-AFTER-LINK",
                    null, CancellationToken, file.Id, promoter.Id, null, null, null));
            Assert.IsType<SqliteException>(allocationAfterDeposit.InnerException);
            await taxService.RegisterAsync(
                deposit.Id, "SYN-ELIGIBILITY-TAX-DOC-001", new DateOnly(2026, 12, 2),
                taxOffice.Id, Money.FromDinars(5000m), null, CancellationToken);
            await settlementService.PrepareAsync(deposit.Id, CancellationToken);

            var eligibilityService = new PromoterPaymentEligibilityService(
                new SqlitePromoterPaymentEligibilityRepository(database));
            var result = await eligibilityService.GetCandidatesAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);

            var candidate = Assert.Single(result.EligibleCandidates);
            Assert.Equal(PromoterPaymentCandidateSourceType.DepositNet, candidate.SourceType);
            Assert.Equal(candidate.Id, candidate.SettlementChequeId);
            Assert.Equal(deposit.Id, candidate.DepositId);
            Assert.Equal(sourceReceipt.Id, candidate.SourceLedgerEntryId);
            Assert.Null(candidate.AllocationDate);
            Assert.Null(candidate.ClientPartyId);
            Assert.Null(candidate.ClientName);
            Assert.Equal(Money.FromDinars(80000m), candidate.SourceAmount);
            Assert.Equal(Money.FromDinars(5000m), candidate.CorrectedAmount);
            Assert.Equal(Money.FromDinars(75000m), candidate.EligibleAmount);
            Assert.Equal(Money.FromDinars(75000m), result.TotalEligibleAmount);
            Assert.Empty(result.BlockedItems);
            Assert.Equal(sourceReceipt.Id, deposit.SourceLedgerEntryId);

            var batchService = new PromoterPaymentBatchService(
                eligibilityService, new SqlitePromoterPaymentBatchRepository(database));
            var draft = await batchService.CreateDraftAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            var draftLine = Assert.Single(draft.Lines);
            Assert.Equal(PromoterPaymentCandidateSourceType.DepositNet, draftLine.SourceType);
            Assert.Null(draftLine.AllocationEntryId);
            Assert.Null(draftLine.AllocationDate);
            Assert.Equal(deposit.Id, draftLine.DepositId);
            Assert.Equal(candidate.SettlementChequeId, draftLine.SettlementChequeId);
            Assert.Equal(Money.FromDinars(75000m).Centimes, draftLine.ProposedAmountCentimes);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => batchService.ReviewLineAsync(
                draft.Id, draftLine.Id, PromoterPaymentBatchLineDecision.Included,
                Money.FromDinars(74999.99m).Centimes, "لا يجوز تجزئة شيك صافي الوديعة", CancellationToken));
            await Assert.ThrowsAsync<ArgumentException>(() => batchService.ReviewLineAsync(
                draft.Id, draftLine.Id, PromoterPaymentBatchLineDecision.Deferred,
                Money.FromDinars(75000m).Centimes, null, CancellationToken));
            await batchService.ReviewLineAsync(
                draft.Id, draftLine.Id, PromoterPaymentBatchLineDecision.Deferred,
                Money.FromDinars(75000m).Centimes, "تأجيل موثق للمراجعة", CancellationToken);
            await batchService.ReviewLineAsync(
                draft.Id, draftLine.Id, PromoterPaymentBatchLineDecision.Included,
                Money.FromDinars(75000m).Centimes, "إعادة إدراج بعد اكتمال المراجعة", CancellationToken);

            // A second draft may be created while the first is still pending,
            // but the same net cheque must be reservable by only one approval.
            var overlappingDraft = await batchService.CreateDraftAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            Assert.Single(overlappingDraft.Lines);

            var approved = await batchService.ApproveAsync(draft.Id, CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                batchService.ApproveAsync(overlappingDraft.Id, CancellationToken));
            Assert.Equal(PromoterPaymentBatchStatus.Approved, approved.Status);
            Assert.Equal(Money.FromDinars(75000m).Centimes, approved.TotalAmountCentimes);
            var reservedEvents = await settlementService.ListAsync(CancellationToken);
            var netChequeSnapshot = Assert.Single(Assert.Single(reservedEvents).Cheques,
                item => item.Cheque.ChequeType == DepositSettlementChequeType.Net);
            Assert.Equal(DepositSettlementChequeStatus.ConsolidatedIntoPromoterBatch, netChequeSnapshot.Status);

            var afterApproval = await eligibilityService.GetCandidatesAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            Assert.Empty(afterApproval.EligibleCandidates);
            var nowBlocked = Assert.Single(afterApproval.BlockedItems);
            Assert.Equal(PromoterPaymentCandidateSourceType.DepositNet, nowBlocked.SourceType);
            Assert.Contains("محجوز", nowBlocked.Reason);

            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            {
                using var updateLine = connection.CreateCommand();
                updateLine.CommandText = """
                    UPDATE promoter_payment_batch_deposit_net_lines
                    SET proposed_amount_centimes = proposed_amount_centimes + 1;
                    """;
                Assert.Throws<SqliteException>(() => updateLine.ExecuteNonQuery());

                using var updateReviewEvent = connection.CreateCommand();
                updateReviewEvent.CommandText = """
                    UPDATE promoter_payment_batch_deposit_net_line_events
                    SET reason = 'tamper';
                    """;
                Assert.Throws<SqliteException>(() => updateReviewEvent.ExecuteNonQuery());

                using var deleteBatchEvent = connection.CreateCommand();
                deleteBatchEvent.CommandText = "DELETE FROM deposit_settlement_cheque_batch_events;";
                Assert.Throws<SqliteException>(() => deleteBatchEvent.ExecuteNonQuery());
            }
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task NetDepositCannotLinkAReceiptAlreadyAllocatedToAClient()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var parties = new SqliteSdcClientSubledgerRepository(database);
            var depositor = await AddPartyAsync(parties, "Synthetic Preallocated Deposit Payer", PartyType.Individual, clock);
            var promoter = await AddPartyAsync(parties, "Synthetic Preallocated Deposit Promoter", PartyType.Organization, clock);
            var file = await AddFileAsync(database, "SYN-PREALLOCATED-DEPOSIT-FILE", clock);

            var sdcLedger = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var sourceReceipt = await sdcLedger.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(80000m),
                new DateOnly(2026, 12, 2), "SYN-PREALLOCATED-DEPOSIT-SOURCE", null, CancellationToken);
            await sdcLedger.PostAsync(
                sourceReceipt.Id, "SYN-PREALLOCATED-DEPOSIT-SOURCE-EVIDENCE", CancellationToken);

            var subledger = new SdcClientSubledgerService(parties, clock);
            await subledger.AllocateReceiptAsync(
                depositor.Id, sourceReceipt.Id, Money.FromDinars(10000m),
                new DateOnly(2026, 12, 2), "SYN-PREALLOCATED-DEPOSIT-ALLOCATION",
                null, CancellationToken, file.Id, promoter.Id, null, null, null);

            var depositService = new OfficeDepositService(
                new SqliteOfficeDepositRepository(database), clock);
            var depositWithAllocatedSource = await Assert.ThrowsAsync<DbUpdateException>(() =>
                depositService.RegisterDepositAsync(
                    TreasuryAccountCode.SDC, file.Id, depositor.Id, promoter.Id, promoter.Id,
                    Money.FromDinars(80000m), new DateOnly(2026, 12, 2),
                    "SYN-PREALLOCATED-DEPOSIT-001", "A receipt already allocated to a client",
                    CancellationToken, sourceReceipt.Id));
            Assert.IsType<SqliteException>(depositWithAllocatedSource.InnerException);

            Assert.Empty(await new SqliteOfficeDepositRepository(database)
                .ListAsync(CancellationToken));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task NetDepositWithHistoricalClientAllocationOnSourceReceiptIsBlocked()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var parties = new SqliteSdcClientSubledgerRepository(database);
            var depositor = await AddPartyAsync(parties, "Synthetic Legacy Conflict Depositor", PartyType.Individual, clock);
            var promoter = await AddPartyAsync(parties, "Synthetic Legacy Conflict Promoter", PartyType.Organization, clock);
            var taxOffice = await AddPartyAsync(parties, "Synthetic Legacy Conflict Tax Office", PartyType.Organization, clock);
            var file = await AddFileAsync(database, "SYN-LEGACY-CONFLICT-FILE", clock);

            var sdcLedger = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var sourceReceipt = await sdcLedger.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(80000m),
                new DateOnly(2026, 12, 2), "SYN-LEGACY-CONFLICT-SOURCE", null, CancellationToken);
            await sdcLedger.PostAsync(
                sourceReceipt.Id, "SYN-LEGACY-CONFLICT-SOURCE-EVIDENCE", CancellationToken);

            var deposits = new SqliteOfficeDepositRepository(database);
            var depositService = new OfficeDepositService(deposits, clock);
            var deposit = await depositService.RegisterDepositAsync(
                TreasuryAccountCode.SDC, file.Id, depositor.Id, promoter.Id, promoter.Id,
                Money.FromDinars(80000m), new DateOnly(2026, 12, 2),
                "SYN-LEGACY-CONFLICT-DEPOSIT", "Synthetic historical conflict",
                CancellationToken, sourceReceipt.Id);

            // Simulate a pre-v16 database that already contained an allocation
            // before the exclusivity trigger existed. Existing history remains
            // readable, but the net-deposit candidate must be blocked.
            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    DROP TRIGGER TR_sdc_client_ledger_entries_block_deposit_source_allocation_insert;
                    """;
                command.ExecuteNonQuery();
            }

            var subledger = new SdcClientSubledgerService(parties, clock);
            await subledger.AllocateReceiptAsync(
                depositor.Id, sourceReceipt.Id, Money.FromDinars(10000m),
                new DateOnly(2026, 12, 2), "SYN-LEGACY-CONFLICT-ALLOCATION",
                null, CancellationToken, file.Id, promoter.Id, null, null, null);

            var verificationRepository = new SqliteTaxVerificationRepository(database);
            var taxService = new TaxVerificationService(deposits, verificationRepository, clock);
            await taxService.RegisterAsync(
                deposit.Id, "SYN-LEGACY-CONFLICT-TAX-DOC", new DateOnly(2026, 12, 2),
                taxOffice.Id, Money.FromDinars(5000m), null, CancellationToken);
            await new DepositSettlementService(
                deposits, verificationRepository,
                new SqliteDepositSettlementRepository(database), clock)
                .PrepareAsync(deposit.Id, CancellationToken);

            var result = await new PromoterPaymentEligibilityService(
                new SqlitePromoterPaymentEligibilityRepository(database))
                .GetCandidatesAsync(
                    promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);

            Assert.Empty(result.EligibleCandidates);
            Assert.Equal(Money.Zero, result.TotalEligibleAmount);
            var blocked = Assert.Single(result.BlockedItems);
            Assert.Equal(PromoterPaymentCandidateSourceType.DepositNet, blocked.SourceType);
            Assert.Equal(Money.FromDinars(75000m), blocked.Amount);
            Assert.Contains("مستخدم مسبقاً في تخصيص زبون", blocked.Reason);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task PromoterBatchApproval_ReservesPartialAllocation_AndRejectsOverlappingDraft()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 5, 8, 0, 0, TimeSpan.Zero));
            var parties = new SqliteSdcClientSubledgerRepository(database);
            var borrower = await AddPartyAsync(parties, "Synthetic Batch Borrower", PartyType.Individual, clock);
            var promoter = await AddPartyAsync(parties, "Synthetic Batch Promoter", PartyType.Organization, clock);
            var file = await AddFileAsync(database, "SYN-BATCH-FILE-001", clock);

            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var subledger = new SdcClientSubledgerService(parties, clock);
            var receipt = await RegisterAndPostAsync(sdc, 100000m, "SYN-BATCH-RECEIPT-001");
            await subledger.AllocateReceiptAsync(
                borrower.Id, receipt.Id, Money.FromDinars(60000m),
                new DateOnly(2026, 12, 5), "SYN-BATCH-ALLOCATION-001", null,
                CancellationToken, file.Id, promoter.Id, null,
                "SYN-BATCH-PROJECT-001", "SYN-BATCH-UNIT-001");

            var eligibilityRepository = new SqlitePromoterPaymentEligibilityRepository(database);
            var eligibilityService = new PromoterPaymentEligibilityService(eligibilityRepository);
            var batchRepository = new SqlitePromoterPaymentBatchRepository(database);
            var batchService = new PromoterPaymentBatchService(eligibilityService, batchRepository);

            var initial = await eligibilityService.GetCandidatesAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            var candidate = Assert.Single(initial.EligibleCandidates);
            Assert.Equal(Money.FromDinars(60000m), candidate.EligibleAmount);
            Assert.Equal(Money.Zero, candidate.ReservedAmount);

            // Drafts do not reserve money. Two drafts may overlap, but only the
            // remaining corrected and unreserved portion can be approved.
            var firstDraft = await batchService.CreateDraftAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            var secondDraft = await batchService.CreateDraftAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            var firstLine = Assert.Single(firstDraft.Lines);
            var secondLine = Assert.Single(secondDraft.Lines);

            // The SQLite CHECK must reject a decision that omits its reason,
            // even when a caller bypasses the application service.
            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            {
                using (var trigger = connection.CreateCommand())
                {
                    trigger.CommandText = """
                        SELECT COUNT(*) FROM sqlite_master
                        WHERE type = 'trigger'
                            AND name IN (
                                'TR_promoter_payment_batch_lines_review_reason_insert',
                                'TR_promoter_payment_batch_lines_review_reason_update'
                            );
                        """;
                    Assert.Equal(2L, Convert.ToInt64(
                        trigger.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture));
                }

                using var invalidReview = connection.CreateCommand();
                invalidReview.CommandText = """
                    UPDATE promoter_payment_batch_lines
                    SET decision = 'Excluded', review_reason = NULL;
                    """;
                Assert.Throws<SqliteException>(() => invalidReview.ExecuteNonQuery());
            }

            await Assert.ThrowsAsync<ArgumentException>(() => batchService.ReviewLineAsync(
                firstDraft.Id, firstLine.Id, PromoterPaymentBatchLineDecision.Excluded,
                firstLine.ProposedAmountCentimes, null, CancellationToken));

            var partialAmount = Money.FromDinars(40000m).Centimes;
            await batchService.ReviewLineAsync(
                firstDraft.Id, firstLine.Id, PromoterPaymentBatchLineDecision.Included,
                partialAmount, "تقسيم جزئي موثق للاعتماد", CancellationToken);

            var approvedFirst = await batchService.ApproveAsync(firstDraft.Id, CancellationToken);
            Assert.Equal(PromoterPaymentBatchStatus.Approved, approvedFirst.Status);
            Assert.Equal(partialAmount, approvedFirst.TotalAmountCentimes);

            // The second draft was created before the first approval. Approval
            // must re-read source corrections and approved reservations in its
            // database transaction instead of trusting the old draft snapshot.
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                batchService.ApproveAsync(secondDraft.Id, CancellationToken));

            var remainingAmount = Money.FromDinars(20000m).Centimes;
            await batchService.ReviewLineAsync(
                secondDraft.Id, secondLine.Id, PromoterPaymentBatchLineDecision.Included,
                remainingAmount, "اعتماد المتبقي غير المستخدم فقط", CancellationToken);
            var approvedSecond = await batchService.ApproveAsync(secondDraft.Id, CancellationToken);
            Assert.Equal(PromoterPaymentBatchStatus.Approved, approvedSecond.Status);
            Assert.Equal(remainingAmount, approvedSecond.TotalAmountCentimes);

            var afterBoth = await eligibilityService.GetCandidatesAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            Assert.Empty(afterBoth.EligibleCandidates);
            Assert.Equal(Money.Zero, afterBoth.TotalEligibleAmount);

            var allBatches = await batchService.ListAsync(CancellationToken);
            Assert.Equal(2, allBatches.Count(item => item.Status == PromoterPaymentBatchStatus.Approved));
            Assert.Equal(Money.FromDinars(60000m).Centimes,
                allBatches.Where(item => item.Status == PromoterPaymentBatchStatus.Approved)
                    .Sum(item => item.TotalAmountCentimes));

            await Assert.ThrowsAsync<InvalidOperationException>(() => batchService.ReviewLineAsync(
                firstDraft.Id, firstLine.Id, PromoterPaymentBatchLineDecision.Excluded,
                partialAmount, "محاولة تعديل بعد الاعتماد", CancellationToken));

            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            {
                using var updateLine = connection.CreateCommand();
                updateLine.CommandText = """
                    UPDATE promoter_payment_batch_lines
                    SET proposed_amount_centimes = proposed_amount_centimes + 1;
                    """;
                Assert.Throws<SqliteException>(() => updateLine.ExecuteNonQuery());

                using var updateEvent = connection.CreateCommand();
                updateEvent.CommandText = """
                    UPDATE promoter_payment_batch_line_events
                    SET reason = 'tamper';
                    """;
                Assert.Throws<SqliteException>(() => updateEvent.ExecuteNonQuery());
            }
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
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
        var file = OfficeFile.Create(reference, "Synthetic promoter eligibility file",
            new DateOnly(2026, 12, 2), clock.UtcNow);
        await new SqliteOfficeFileRepository(database).AddAsync(file, CancellationToken);
        return file;
    }

    private static async Task<LedgerEntry> RegisterAndPostAsync(
        ISdcLedgerService service,
        decimal amount,
        string reference)
    {
        var entry = await service.RegisterPendingAsync(
            LedgerDirection.Receipt, Money.FromDinars(amount),
            new DateOnly(2026, 12, 2), reference, null, CancellationToken);
        return await service.PostAsync(entry.Id, reference + "-EVIDENCE", CancellationToken);
    }

    private static string NewDatabasePath() =>
        Path.Combine(Path.GetTempPath(), "ComptaOPN-PromoterEligibility-Tests", Guid.NewGuid().ToString("N"), "office.db");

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
        if (!string.IsNullOrWhiteSpace(parent) && Directory.Exists(parent)
            && !Directory.EnumerateFileSystemEntries(parent).Any())
            Directory.Delete(parent);
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }
}
