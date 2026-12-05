using Microsoft.Data.Sqlite;
using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class PromoterPaymentChequeTests
{
    private const string Key = "Synthetic-Only-Promoter-Cheque-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task IssuesOneSdcChequeForApprovedBatch_AndReportReproducesApprovedLinesExactly()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero));
            var parties = new SqliteSdcClientSubledgerRepository(database);
            var borrower = await AddPartyAsync(parties, "Synthetic Cheque Client", PartyType.Individual, clock);
            var promoter = await AddPartyAsync(parties, "Synthetic Cheque Promoter", PartyType.Organization, clock);
            var file = await AddFileAsync(database, "SYN-CHEQUE-FILE-001", clock);

            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var subledger = new SdcClientSubledgerService(parties, clock);
            var firstReceipt = await RegisterAndPostAsync(sdc, 100000m, "SYN-CHEQUE-RECEIPT-001");
            await subledger.AllocateReceiptAsync(
                borrower.Id, firstReceipt.Id, Money.FromDinars(75000m),
                new DateOnly(2026, 12, 5), "SYN-CHEQUE-ALLOC-001", null,
                CancellationToken, file.Id, promoter.Id, null,
                "SYN-CHEQUE-PROJECT-001", "SYN-CHEQUE-UNIT-001");

            var eligibility = new PromoterPaymentEligibilityService(
                new SqlitePromoterPaymentEligibilityRepository(database));
            var batchService = new PromoterPaymentBatchService(
                eligibility, new SqlitePromoterPaymentBatchRepository(database));
            var chequeService = new PromoterPaymentChequeService(
                batchService, new SqlitePromoterPaymentChequeRepository(database));

            var draft = await batchService.CreateDraftAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() => chequeService.IssueAsync(
                draft.Id, "SYN-PROMOTER-CHEQUE-001", new DateOnly(2026, 12, 5), CancellationToken));

            var approved = await batchService.ApproveAsync(draft.Id, CancellationToken);
            Assert.Equal(PromoterPaymentBatchStatus.Approved, approved.Status);
            Assert.Equal(Money.FromDinars(75000m).Centimes, approved.TotalAmountCentimes);

            var cheque = await chequeService.IssueAsync(
                approved.Id, "SYN-PROMOTER-CHEQUE-001", new DateOnly(2026, 12, 5), CancellationToken);
            Assert.Equal(approved.Id, cheque.BatchId);
            Assert.Equal(approved.TreasuryAccountId, cheque.TreasuryAccountId);
            Assert.Equal("SDC", cheque.TreasuryAccountCode);
            Assert.Equal(promoter.Id, cheque.PayeePartyId);
            Assert.Equal("Synthetic Cheque Promoter", cheque.PayeeName);
            Assert.Equal(Money.FromDinars(75000m).Centimes, cheque.AmountCentimes);
            Assert.Equal("SYN-PROMOTER-CHEQUE-001", cheque.ChequeNumber);

            var lifecycle = await chequeService.GetLifecycleAsync(approved.Id, CancellationToken);
            Assert.NotNull(lifecycle);
            Assert.Equal(PromoterPaymentChequeStatus.Issued, lifecycle.Status);
            Assert.Collection(lifecycle.Events, item =>
            {
                Assert.Equal(PromoterPaymentChequeEventType.Issued, item.EventType);
                Assert.Equal(1, item.Sequence);
            });
            await Assert.ThrowsAsync<ArgumentException>(() => chequeService.RecordLifecycleEventAsync(
                approved.Id, PromoterPaymentChequeEventType.Delivered, null, null, null, CancellationToken));
            await chequeService.RecordLifecycleEventAsync(
                approved.Id, PromoterPaymentChequeEventType.Delivered,
                "SYN-PROMOTER-DELIVERY-001", null, null, CancellationToken);

            var pendingDisbursement = await sdc.RegisterPendingAsync(
                LedgerDirection.Disbursement,
                Money.FromDinars(75000m),
                new DateOnly(2026, 12, 5),
                "SYN-PROMOTER-DISBURSEMENT-001",
                null,
                CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() => chequeService.RecordLifecycleEventAsync(
                approved.Id, PromoterPaymentChequeEventType.Cleared,
                "SYN-PROMOTER-CLEARING-001", null, pendingDisbursement.Id, CancellationToken));
            await sdc.PostAsync(pendingDisbursement.Id, "SYN-PROMOTER-POSTED-DISBURSEMENT-001", CancellationToken);
            var balanceBeforeLifecycleClear = await sdc.GetPostedBalanceAsync(CancellationToken);
            await chequeService.RecordLifecycleEventAsync(
                approved.Id, PromoterPaymentChequeEventType.Cleared,
                "SYN-PROMOTER-CLEARING-001", null, pendingDisbursement.Id, CancellationToken);
            var clearedLifecycle = await chequeService.GetLifecycleAsync(approved.Id, CancellationToken);
            Assert.NotNull(clearedLifecycle);
            Assert.Equal(PromoterPaymentChequeStatus.Cleared, clearedLifecycle.Status);
            Assert.Equal(3, clearedLifecycle.Events.Count);
            Assert.Equal(balanceBeforeLifecycleClear, await sdc.GetPostedBalanceAsync(CancellationToken));

            var secondReceipt = await RegisterAndPostAsync(sdc, 100000m, "SYN-CHEQUE-RECEIPT-002");
            await subledger.AllocateReceiptAsync(
                borrower.Id, secondReceipt.Id, Money.FromDinars(75000m),
                new DateOnly(2026, 12, 5), "SYN-CHEQUE-ALLOC-002", null,
                CancellationToken, file.Id, promoter.Id, null,
                "SYN-CHEQUE-PROJECT-001", "SYN-CHEQUE-UNIT-001");
            var secondDraft = await batchService.CreateDraftAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            var secondApproved = await batchService.ApproveAsync(secondDraft.Id, CancellationToken);
            await chequeService.IssueAsync(
                secondApproved.Id, "SYN-PROMOTER-CHEQUE-002", new DateOnly(2026, 12, 5), CancellationToken);
            await chequeService.RecordLifecycleEventAsync(
                secondApproved.Id, PromoterPaymentChequeEventType.Delivered,
                "SYN-PROMOTER-DELIVERY-002", null, null, CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() => chequeService.RecordLifecycleEventAsync(
                secondApproved.Id, PromoterPaymentChequeEventType.Cleared,
                "SYN-PROMOTER-CLEARING-002", null, pendingDisbursement.Id, CancellationToken));
            var secondLifecycle = await chequeService.GetLifecycleAsync(secondApproved.Id, CancellationToken);
            Assert.NotNull(secondLifecycle);
            Assert.Equal(PromoterPaymentChequeStatus.Delivered, secondLifecycle.Status);
            Assert.Equal(2, secondLifecycle.Events.Count);

            var report = await chequeService.GetReportAsync(approved.Id, CancellationToken);
            Assert.Equal(approved.Id, report.BatchId);
            Assert.Equal(approved.PromoterName, report.PromoterName);
            Assert.Equal("SDC", report.TreasuryAccountCode);
            Assert.Equal(approved.TotalAmountCentimes, report.TotalAmountCentimes);
            Assert.Equal(cheque.AmountCentimes, report.Cheque.AmountCentimes);
            var line = Assert.Single(report.Lines);
            Assert.Equal("Synthetic Cheque Client", line.ClientName);
            Assert.Equal("SYN-CHEQUE-FILE-001", line.OfficeFileReference);
            Assert.Equal("SYN-CHEQUE-PROJECT-001", line.ProjectReference);
            Assert.Equal("SYN-CHEQUE-UNIT-001", line.PropertyUnitReference);
            Assert.Equal("SYN-CHEQUE-RECEIPT-001", line.SourceReference);
            Assert.Equal(Money.FromDinars(75000m).Centimes, line.ProposedAmountCentimes);
            Assert.Equal(report.TotalAmountCentimes,
                report.Lines.Aggregate(0L, (sum, item) => checked(sum + item.ProposedAmountCentimes)));

            await Assert.ThrowsAsync<InvalidOperationException>(() => chequeService.IssueAsync(
                approved.Id, "SYN-PROMOTER-CHEQUE-002", new DateOnly(2026, 12, 5), CancellationToken));

            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            {
                using var update = connection.CreateCommand();
                update.CommandText = """
                    UPDATE promoter_payment_cheques
                    SET amount_centimes = amount_centimes + 1;
                    """;
                Assert.Throws<SqliteException>(() => update.ExecuteNonQuery());

                using var delete = connection.CreateCommand();
                delete.CommandText = "DELETE FROM promoter_payment_cheques;";
                Assert.Throws<SqliteException>(() => delete.ExecuteNonQuery());

                using var eventUpdate = connection.CreateCommand();
                eventUpdate.CommandText = "UPDATE promoter_payment_cheque_events SET notes = 'tampered';";
                Assert.Throws<SqliteException>(() => eventUpdate.ExecuteNonQuery());

                using var eventDelete = connection.CreateCommand();
                eventDelete.CommandText = "DELETE FROM promoter_payment_cheque_events;";
                Assert.Throws<SqliteException>(() => eventDelete.ExecuteNonQuery());
            }

            var reread = await chequeService.GetReportAsync(approved.Id, CancellationToken);
            Assert.Equal(report.TotalAmountCentimes, reread.Cheque.AmountCentimes);
            Assert.Equal(report.Cheque.ChequeNumber, reread.Cheque.ChequeNumber);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task NetDepositIsPaidOnlyThroughAggregatePromoterCheque_AndSettlementWaitsForTaxCheque()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
            var parties = new SqliteSdcClientSubledgerRepository(database);
            var depositor = await AddPartyAsync(parties, "Synthetic Net Deposit Payer", PartyType.Individual, clock);
            var promoter = await AddPartyAsync(parties, "Synthetic Net Deposit Promoter", PartyType.Organization, clock);
            var taxOffice = await AddPartyAsync(parties, "Synthetic Net Deposit Tax Office", PartyType.Organization, clock);
            var file = await AddFileAsync(database, "SYN-NET-BATCH-FILE-001", clock);

            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var deposits = new SqliteOfficeDepositRepository(database);
            var depositService = new OfficeDepositService(deposits, clock);
            var verificationRepository = new SqliteTaxVerificationRepository(database);
            var taxService = new TaxVerificationService(deposits, verificationRepository, clock);
            var settlementRepository = new SqliteDepositSettlementRepository(database);
            var settlementService = new DepositSettlementService(
                deposits, verificationRepository, settlementRepository, clock);

            var sourceReceipt = await RegisterAndPostAsync(
                sdc, 80000m, "SYN-NET-BATCH-SOURCE-001");
            var allocationReceipt = await RegisterAndPostAsync(
                sdc, 20000m, "SYN-NET-BATCH-CLIENT-RECEIPT-001");
            var subledger = new SdcClientSubledgerService(parties, clock);
            await subledger.AllocateReceiptAsync(
                depositor.Id, allocationReceipt.Id, Money.FromDinars(20000m),
                new DateOnly(2026, 12, 2), "SYN-NET-BATCH-CLIENT-ALLOCATION-001",
                null, CancellationToken, file.Id, promoter.Id, null,
                "SYN-NET-BATCH-PROJECT-001", "SYN-NET-BATCH-UNIT-001");
            var deposit = await depositService.RegisterDepositAsync(
                TreasuryAccountCode.SDC, file.Id, depositor.Id, promoter.Id, promoter.Id,
                Money.FromDinars(80000m), new DateOnly(2026, 12, 2),
                "SYN-NET-BATCH-DEPOSIT-001", "Synthetic net-deposit batch test",
                CancellationToken, sourceReceipt.Id);
            await taxService.RegisterAsync(
                deposit.Id, "SYN-NET-BATCH-TAX-DOC-001", new DateOnly(2026, 12, 3),
                taxOffice.Id, Money.FromDinars(5000m), null, CancellationToken);

            var settlement = await settlementService.PrepareAsync(deposit.Id, CancellationToken);
            Assert.Equal(Money.FromDinars(75000m), settlement.NetAmount);
            var settlementCheques = await settlementRepository.ListChequesAsync(settlement.Id, CancellationToken);
            var netCheque = Assert.Single(
                settlementCheques, item => item.ChequeType == DepositSettlementChequeType.Net);
            var taxCheque = Assert.Single(
                settlementCheques, item => item.ChequeType == DepositSettlementChequeType.Tax);

            var batchService = new PromoterPaymentBatchService(
                new PromoterPaymentEligibilityService(
                    new SqlitePromoterPaymentEligibilityRepository(database)),
                new SqlitePromoterPaymentBatchRepository(database));
            var promoterChequeService = new PromoterPaymentChequeService(
                batchService, new SqlitePromoterPaymentChequeRepository(database));

            var draft = await batchService.CreateDraftAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            Assert.Equal(2, draft.Lines.Count);
            var draftLine = Assert.Single(
                draft.Lines, item => item.SourceType == PromoterPaymentCandidateSourceType.DepositNet);
            var allocationDraftLine = Assert.Single(
                draft.Lines, item => item.SourceType == PromoterPaymentCandidateSourceType.ClientReceiptAllocation);
            Assert.Equal(netCheque.Id, draftLine.SettlementChequeId);
            Assert.Equal(Money.FromDinars(75000m).Centimes, draftLine.ProposedAmountCentimes);
            Assert.Equal(Money.FromDinars(20000m).Centimes, allocationDraftLine.ProposedAmountCentimes);

            var approved = await batchService.ApproveAsync(draft.Id, CancellationToken);
            Assert.Equal(PromoterPaymentBatchStatus.Approved, approved.Status);
            Assert.Equal(Money.FromDinars(95000m).Centimes, approved.TotalAmountCentimes);

            var aggregateCheque = await promoterChequeService.IssueAsync(
                approved.Id, "SYN-NET-BATCH-PROMOTER-CHQ-001",
                new DateOnly(2026, 12, 5), CancellationToken);
            Assert.Equal(promoter.Id, aggregateCheque.PayeePartyId);
            Assert.Equal(Money.FromDinars(95000m).Centimes, aggregateCheque.AmountCentimes);
            var report = await promoterChequeService.GetReportAsync(approved.Id, CancellationToken);
            Assert.Equal(Money.FromDinars(95000m).Centimes, report.TotalAmountCentimes);
            Assert.Equal(
                report.TotalAmountCentimes,
                report.Lines.Aggregate(0L, (sum, item) => checked(sum + item.ProposedAmountCentimes)));
            Assert.Equal(2, report.Lines.Count);
            var reportLine = Assert.Single(
                report.Lines, item => item.SourceType == PromoterPaymentCandidateSourceType.DepositNet);
            Assert.Contains(report.Lines,
                item => item.SourceType == PromoterPaymentCandidateSourceType.ClientReceiptAllocation);
            Assert.Null(reportLine.ClientName);
            Assert.Null(reportLine.AllocationDate);
            Assert.Equal(netCheque.Id, reportLine.SettlementChequeId);

            await promoterChequeService.RecordLifecycleEventAsync(
                approved.Id, PromoterPaymentChequeEventType.Delivered,
                "SYN-NET-BATCH-AGGREGATE-DELIVERY-001", null, null, CancellationToken);
            var aggregateDebit = await sdc.RegisterPendingAsync(
                LedgerDirection.Disbursement, Money.FromDinars(95000m),
                new DateOnly(2026, 12, 5), "SYN-NET-BATCH-AGGREGATE-DEBIT-001",
                null, CancellationToken);
            await sdc.PostAsync(
                aggregateDebit.Id, "SYN-NET-BATCH-AGGREGATE-DEBIT-EVIDENCE-001", CancellationToken);
            var balanceBeforeAggregateClearEvent = await sdc.GetPostedBalanceAsync(CancellationToken);

            await promoterChequeService.RecordLifecycleEventAsync(
                approved.Id, PromoterPaymentChequeEventType.Cleared,
                "SYN-NET-BATCH-AGGREGATE-CLEAR-001", null, aggregateDebit.Id, CancellationToken);
            Assert.Equal(balanceBeforeAggregateClearEvent, await sdc.GetPostedBalanceAsync(CancellationToken));

            var batchEvents = await settlementRepository.ListChequeBatchEventsAsync(netCheque.Id, CancellationToken);
            Assert.Collection(batchEvents,
                item =>
                {
                    Assert.Equal(1, item.Sequence);
                    Assert.Equal(DepositSettlementChequeBatchEventType.ConsolidatedIntoPromoterBatch, item.EventType);
                    Assert.Equal(approved.Id, item.PromoterPaymentBatchId);
                    Assert.Equal(draftLine.Id, item.PromoterPaymentBatchLineId);
                    Assert.Null(item.PromoterPaymentChequeId);
                },
                item =>
                {
                    Assert.Equal(2, item.Sequence);
                    Assert.Equal(DepositSettlementChequeBatchEventType.PaidThroughPromoterBatch, item.EventType);
                    Assert.Equal(approved.Id, item.PromoterPaymentBatchId);
                    Assert.Equal(aggregateCheque.Id, item.PromoterPaymentChequeId);
                    Assert.Equal("SYN-NET-BATCH-AGGREGATE-CLEAR-001", item.EvidenceReference);
                });
            Assert.Empty(await settlementRepository.ListChequeEventsAsync(netCheque.Id, CancellationToken));

            var afterNetBatchPayment = await depositService.GetAsync(deposit.Id, CancellationToken);
            Assert.NotNull(afterNetBatchPayment);
            Assert.Equal(OfficeDepositStatus.SettlementPrepared, afterNetBatchPayment.Status);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                settlementService.RecordChequeEventAsync(
                    netCheque.Id, DepositSettlementChequeEventType.Issued,
                    clock.UtcNow, "SYN-NET-BATCH-INDIVIDUAL-CHQ-001",
                    new DateOnly(2026, 12, 5), null, null, null, CancellationToken));

            await settlementService.RecordChequeEventAsync(
                taxCheque.Id, DepositSettlementChequeEventType.Issued,
                clock.UtcNow, "SYN-NET-BATCH-TAX-CHQ-001",
                new DateOnly(2026, 12, 5), null, null, null, CancellationToken);
            await settlementService.RecordChequeEventAsync(
                taxCheque.Id, DepositSettlementChequeEventType.Delivered,
                clock.UtcNow.AddMinutes(1), null, null,
                "SYN-NET-BATCH-TAX-DELIVERY-001", null, null, CancellationToken);
            var taxDebit = await sdc.RegisterPendingAsync(
                LedgerDirection.Disbursement, Money.FromDinars(5000m),
                new DateOnly(2026, 12, 5), "SYN-NET-BATCH-TAX-DEBIT-001",
                null, CancellationToken);
            await sdc.PostAsync(taxDebit.Id, "SYN-NET-BATCH-TAX-DEBIT-EVIDENCE-001", CancellationToken);
            var balanceBeforeTaxClearEvent = await sdc.GetPostedBalanceAsync(CancellationToken);
            await settlementService.RecordChequeEventAsync(
                taxCheque.Id, DepositSettlementChequeEventType.Cleared,
                clock.UtcNow.AddMinutes(2), null, null,
                "SYN-NET-BATCH-TAX-CLEAR-001", null, taxDebit.Id, CancellationToken);
            Assert.Equal(balanceBeforeTaxClearEvent, await sdc.GetPostedBalanceAsync(CancellationToken));

            var settledDeposit = await depositService.GetAsync(deposit.Id, CancellationToken);
            Assert.NotNull(settledDeposit);
            Assert.Equal(OfficeDepositStatus.Settled, settledDeposit.Status);

            var finalSettlement = Assert.Single(await settlementService.ListAsync(CancellationToken));
            Assert.Equal(
                DepositSettlementChequeStatus.PaidThroughPromoterBatch,
                finalSettlement.Cheques.Single(item => item.Cheque.Id == netCheque.Id).Status);
            Assert.Equal(
                DepositSettlementChequeStatus.Cleared,
                finalSettlement.Cheques.Single(item => item.Cheque.Id == taxCheque.Id).Status);

            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    SELECT COUNT(*)
                    FROM ledger_entries
                    WHERE direction = 'Disbursement'
                        AND status = 'Posted';
                    """;
                Assert.Equal(2L, Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task ChequeNumberCannotBeReusedWithinSdcAccount()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero));
            var parties = new SqliteSdcClientSubledgerRepository(database);
            var client = await AddPartyAsync(parties, "Synthetic Duplicate Cheque Client", PartyType.Individual, clock);
            var promoter = await AddPartyAsync(parties, "Synthetic Duplicate Cheque Promoter", PartyType.Organization, clock);
            var file = await AddFileAsync(database, "SYN-CHEQUE-FILE-002", clock);
            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var subledger = new SdcClientSubledgerService(parties, clock);
            var eligibility = new PromoterPaymentEligibilityService(
                new SqlitePromoterPaymentEligibilityRepository(database));
            var batchService = new PromoterPaymentBatchService(
                eligibility, new SqlitePromoterPaymentBatchRepository(database));
            var chequeService = new PromoterPaymentChequeService(
                batchService, new SqlitePromoterPaymentChequeRepository(database));

            var firstReceipt = await RegisterAndPostAsync(sdc, 50000m, "SYN-CHEQUE-DUP-RECEIPT-001");
            await subledger.AllocateReceiptAsync(
                client.Id, firstReceipt.Id, Money.FromDinars(20000m),
                new DateOnly(2026, 12, 5), "SYN-CHEQUE-DUP-ALLOC-001", null,
                CancellationToken, file.Id, promoter.Id, null, "SYN-DUP-PROJECT", "SYN-DUP-UNIT");
            var firstDraft = await batchService.CreateDraftAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            var firstApproved = await batchService.ApproveAsync(firstDraft.Id, CancellationToken);
            await chequeService.IssueAsync(
                firstApproved.Id, "SYN-DUPLICATE-CHEQUE-001", new DateOnly(2026, 12, 5), CancellationToken);

            var secondReceipt = await RegisterAndPostAsync(sdc, 40000m, "SYN-CHEQUE-DUP-RECEIPT-002");
            await subledger.AllocateReceiptAsync(
                client.Id, secondReceipt.Id, Money.FromDinars(15000m),
                new DateOnly(2026, 12, 5), "SYN-CHEQUE-DUP-ALLOC-002", null,
                CancellationToken, file.Id, promoter.Id, null, "SYN-DUP-PROJECT", "SYN-DUP-UNIT");
            var secondDraft = await batchService.CreateDraftAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), CancellationToken);
            var secondApproved = await batchService.ApproveAsync(secondDraft.Id, CancellationToken);

            await Assert.ThrowsAsync<InvalidOperationException>(() => chequeService.IssueAsync(
                secondApproved.Id, "SYN-DUPLICATE-CHEQUE-001", new DateOnly(2026, 12, 5), CancellationToken));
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
        var file = OfficeFile.Create(reference, "Synthetic promoter cheque file",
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
        Path.Combine(Path.GetTempPath(), "ComptaOPN-PromoterCheque-Tests", Guid.NewGuid().ToString("N"), "office.db");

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
