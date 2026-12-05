using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class DepositSettlementTests
{
    private const string Key = "Synthetic-Only-Deposit-Settlement-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TaxDebtCreatesLinkedTaxAndNetCheques_AndDepositSettlesOnlyAfterBothClear()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var parties = new SqliteSdcClientSubledgerRepository(database);
            var depositor = Party.Create("Synthetic Settlement Depositor", PartyType.Individual, null, clock.UtcNow);
            var rightsHolder = Party.Create("Synthetic Settlement Rights Holder", PartyType.Individual, null, clock.UtcNow);
            var taxOffice = Party.Create("Synthetic Settlement Tax Office", PartyType.Organization, null, clock.UtcNow);
            foreach (var party in new[] { depositor, rightsHolder, taxOffice })
                await parties.AddPartyAsync(party, CancellationToken);

            var file = OfficeFile.Create(
                "SYN-SETTLEMENT-FILE-001", "Synthetic settlement file",
                new DateOnly(2026, 12, 2), clock.UtcNow);
            await new SqliteOfficeFileRepository(database).AddAsync(file, CancellationToken);

            var deposits = new SqliteOfficeDepositRepository(database);
            var depositService = new OfficeDepositService(deposits, clock);
            var verificationRepository = new SqliteTaxVerificationRepository(database);
            var taxService = new TaxVerificationService(deposits, verificationRepository, clock);
            var settlementRepository = new SqliteDepositSettlementRepository(database);
            var settlementService = new DepositSettlementService(
                deposits, verificationRepository, settlementRepository, clock);

            var sourceReceiptId = await AddPostedSdcReceiptAsync(
                database, clock, Money.FromDinars(250000m), "SYN-SETTLEMENT-SOURCE-001");
            var deposit = await depositService.RegisterDepositAsync(
                TreasuryAccountCode.SDC, file.Id, depositor.Id, rightsHolder.Id, null,
                Money.FromDinars(250000m), new DateOnly(2026, 11, 28),
                "SYN-SETTLEMENT-DEPOSIT-001", "Synthetic deposit", CancellationToken, sourceReceiptId);
            await taxService.RegisterAsync(
                deposit.Id, "SYN-SETTLEMENT-TAX-DOC-001", new DateOnly(2026, 12, 1),
                taxOffice.Id, Money.FromDinars(12500m), null, CancellationToken);

            var settlement = await settlementService.PrepareAsync(deposit.Id, CancellationToken);
            Assert.Equal(Money.FromDinars(250000m), settlement.OriginalAmount);
            Assert.Equal(Money.FromDinars(12500m), settlement.TaxAmount);
            Assert.Equal(Money.FromDinars(237500m), settlement.NetAmount);
            Assert.Equal(settlement.OriginalAmount.Centimes,
                checked(settlement.TaxAmount.Centimes + settlement.NetAmount.Centimes));

            var cheques = await settlementRepository.ListChequesAsync(settlement.Id, CancellationToken);
            Assert.Equal(2, cheques.Count);
            var taxCheque = Assert.Single(cheques, item => item.ChequeType == DepositSettlementChequeType.Tax);
            var netCheque = Assert.Single(cheques, item => item.ChequeType == DepositSettlementChequeType.Net);
            Assert.Equal(taxOffice.Id, taxCheque.PayeePartyId);
            Assert.Equal(rightsHolder.Id, netCheque.PayeePartyId);
            Assert.Equal(settlement.TaxAmount, taxCheque.Amount);
            Assert.Equal(settlement.NetAmount, netCheque.Amount);

            var preparedDeposit = await depositService.GetAsync(deposit.Id, CancellationToken);
            Assert.NotNull(preparedDeposit);
            Assert.Equal(OfficeDepositStatus.SettlementPrepared, preparedDeposit.Status);

            await IssueAndDeliverAsync(settlementService, taxCheque.Id, "SYN-TAX-CHEQUE-001");
            await IssueAndDeliverAsync(settlementService, netCheque.Id, "SYN-NET-CHEQUE-001");

            var issuedSnapshot = Assert.Single(await settlementService.ListAsync(CancellationToken));
            Assert.Equal(
                "SYN-TAX-CHEQUE-001",
                issuedSnapshot.Cheques.Single(item => item.Cheque.ChequeType == DepositSettlementChequeType.Tax).CurrentChequeNumber);
            Assert.Equal(
                "SYN-NET-CHEQUE-001",
                issuedSnapshot.Cheques.Single(item => item.Cheque.ChequeType == DepositSettlementChequeType.Net).CurrentChequeNumber);

            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var wrongAmount = await RegisterAndPostDisbursementAsync(
                sdc, 12501m, "SYN-SETTLEMENT-WRONG-AMOUNT");
            var opn = new OpnLedgerService(new SqliteOpnLedgerRepository(database), clock);
            var wrongAccount = await RegisterAndPostDisbursementAsync(
                opn, 12500m, "SYN-SETTLEMENT-WRONG-ACCOUNT");
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                settlementService.RecordChequeEventAsync(
                    taxCheque.Id, DepositSettlementChequeEventType.Cleared,
                    clock.UtcNow, null, null, "SYN-TAX-CLEAR-WRONG-ACCOUNT",
                    null, wrongAccount.Id, CancellationToken));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                settlementService.RecordChequeEventAsync(
                    taxCheque.Id, DepositSettlementChequeEventType.Cleared,
                    clock.UtcNow, null, null, "SYN-TAX-CLEAR-INVALID",
                    null, wrongAmount.Id, CancellationToken));

            var taxDebit = await RegisterAndPostDisbursementAsync(
                sdc, 12500m, "SYN-SETTLEMENT-TAX-DEBIT");
            var netDebit = await RegisterAndPostDisbursementAsync(
                sdc, 237500m, "SYN-SETTLEMENT-NET-DEBIT");

            await settlementService.RecordChequeEventAsync(
                taxCheque.Id, DepositSettlementChequeEventType.Cleared,
                clock.UtcNow, null, null, "SYN-TAX-CLEAR-001",
                null, taxDebit.Id, CancellationToken);

            var partiallyClearedDeposit = await depositService.GetAsync(deposit.Id, CancellationToken);
            Assert.NotNull(partiallyClearedDeposit);
            Assert.Equal(OfficeDepositStatus.SettlementPrepared, partiallyClearedDeposit.Status);

            await settlementService.RecordChequeEventAsync(
                netCheque.Id, DepositSettlementChequeEventType.Cleared,
                clock.UtcNow, null, null, "SYN-NET-CLEAR-001",
                null, netDebit.Id, CancellationToken);

            var settledDeposit = await depositService.GetAsync(deposit.Id, CancellationToken);
            Assert.NotNull(settledDeposit);
            Assert.Equal(OfficeDepositStatus.Settled, settledDeposit.Status);

            var snapshots = await settlementService.ListAsync(CancellationToken);
            var snapshot = Assert.Single(snapshots);
            Assert.All(snapshot.Cheques, item => Assert.Equal(DepositSettlementChequeStatus.Cleared, item.Status));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task ZeroTaxDebtCreatesOnlyNetCheque_AndNoZeroValueTaxCheque()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var parties = new SqliteSdcClientSubledgerRepository(database);
            var depositor = Party.Create("Synthetic Zero Tax Depositor", PartyType.Individual, null, clock.UtcNow);
            var rightsHolder = Party.Create("Synthetic Zero Tax Rights Holder", PartyType.Individual, null, clock.UtcNow);
            var taxOffice = Party.Create("Synthetic Zero Tax Office", PartyType.Organization, null, clock.UtcNow);
            foreach (var party in new[] { depositor, rightsHolder, taxOffice })
                await parties.AddPartyAsync(party, CancellationToken);

            var file = OfficeFile.Create(
                "SYN-SETTLEMENT-FILE-002", "Synthetic zero-tax settlement file",
                new DateOnly(2026, 12, 2), clock.UtcNow);
            await new SqliteOfficeFileRepository(database).AddAsync(file, CancellationToken);

            var deposits = new SqliteOfficeDepositRepository(database);
            var depositService = new OfficeDepositService(deposits, clock);
            var verificationRepository = new SqliteTaxVerificationRepository(database);
            var taxService = new TaxVerificationService(deposits, verificationRepository, clock);
            var settlementRepository = new SqliteDepositSettlementRepository(database);
            var settlementService = new DepositSettlementService(
                deposits, verificationRepository, settlementRepository, clock);

            var sourceReceiptId = await AddPostedSdcReceiptAsync(
                database, clock, Money.FromDinars(40000m), "SYN-SETTLEMENT-SOURCE-002");
            var deposit = await depositService.RegisterDepositAsync(
                TreasuryAccountCode.SDC, file.Id, depositor.Id, rightsHolder.Id, null,
                Money.FromDinars(40000m), new DateOnly(2026, 11, 29),
                "SYN-SETTLEMENT-ZERO-TAX-001", null, CancellationToken, sourceReceiptId);
            await taxService.RegisterAsync(
                deposit.Id, "SYN-SETTLEMENT-ZERO-DOC-001", new DateOnly(2026, 12, 1),
                taxOffice.Id, Money.Zero, null, CancellationToken);

            var settlement = await settlementService.PrepareAsync(deposit.Id, CancellationToken);
            Assert.Equal(Money.Zero, settlement.TaxAmount);
            Assert.Equal(settlement.OriginalAmount, settlement.NetAmount);

            var cheques = await settlementRepository.ListChequesAsync(settlement.Id, CancellationToken);
            var cheque = Assert.Single(cheques);
            Assert.Equal(DepositSettlementChequeType.Net, cheque.ChequeType);
            Assert.Equal(rightsHolder.Id, cheque.PayeePartyId);
            Assert.Equal(settlement.OriginalAmount, cheque.Amount);
            Assert.DoesNotContain(cheques, item => item.ChequeType == DepositSettlementChequeType.Tax);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task DocumentedTaxDebtGreaterThanDeposit_IsRejectedWithoutCreatingSettlement()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var parties = new SqliteSdcClientSubledgerRepository(database);
            var depositor = Party.Create("Synthetic Excess Tax Depositor", PartyType.Individual, null, clock.UtcNow);
            var rightsHolder = Party.Create("Synthetic Excess Tax Rights Holder", PartyType.Individual, null, clock.UtcNow);
            var taxOffice = Party.Create("Synthetic Excess Tax Office", PartyType.Organization, null, clock.UtcNow);
            foreach (var party in new[] { depositor, rightsHolder, taxOffice })
                await parties.AddPartyAsync(party, CancellationToken);
            var file = OfficeFile.Create(
                "SYN-SETTLEMENT-FILE-003", "Synthetic excess tax file",
                new DateOnly(2026, 12, 2), clock.UtcNow);
            await new SqliteOfficeFileRepository(database).AddAsync(file, CancellationToken);

            var deposits = new SqliteOfficeDepositRepository(database);
            var depositService = new OfficeDepositService(deposits, clock);
            var verificationRepository = new SqliteTaxVerificationRepository(database);
            var taxService = new TaxVerificationService(deposits, verificationRepository, clock);
            var settlementRepository = new SqliteDepositSettlementRepository(database);
            var settlementService = new DepositSettlementService(
                deposits, verificationRepository, settlementRepository, clock);

            var sourceReceiptId = await AddPostedSdcReceiptAsync(
                database, clock, Money.FromDinars(1000m), "SYN-SETTLEMENT-SOURCE-003");
            var deposit = await depositService.RegisterDepositAsync(
                TreasuryAccountCode.SDC, file.Id, depositor.Id, rightsHolder.Id, null,
                Money.FromDinars(1000m), new DateOnly(2026, 11, 29),
                "SYN-SETTLEMENT-EXCESS-001", null, CancellationToken, sourceReceiptId);
            await taxService.RegisterAsync(
                deposit.Id, "SYN-SETTLEMENT-EXCESS-DOC-001", new DateOnly(2026, 12, 1),
                taxOffice.Id, Money.FromDinars(1000.01m), null, CancellationToken);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                settlementService.PrepareAsync(deposit.Id, CancellationToken));
            Assert.Null(await settlementRepository.GetByDepositIdAsync(deposit.Id, CancellationToken));
            var stillVerified = await depositService.GetAsync(deposit.Id, CancellationToken);
            Assert.NotNull(stillVerified);
            Assert.Equal(OfficeDepositStatus.TaxVerified, stillVerified.Status);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    private static async Task<Guid> AddPostedSdcReceiptAsync(
        SqliteOfficeDatabase database,
        FixedClock clock,
        Money amount,
        string reference)
    {
        var ledger = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
        var entry = await ledger.RegisterPendingAsync(
            LedgerDirection.Receipt, amount, new DateOnly(2026, 12, 2),
            reference, null, CancellationToken);
        await ledger.PostAsync(entry.Id, reference + "-EVIDENCE", CancellationToken);
        return entry.Id;
    }

    private static async Task IssueAndDeliverAsync(
        IDepositSettlementService service,
        Guid chequeId,
        string chequeNumber)
    {
        var now = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        await service.RecordChequeEventAsync(
            chequeId, DepositSettlementChequeEventType.Issued,
            now, chequeNumber, new DateOnly(2026, 12, 2),
            null, null, null, CancellationToken);
        await service.RecordChequeEventAsync(
            chequeId, DepositSettlementChequeEventType.Delivered,
            now.AddMinutes(1), null, null,
            "SYN-DELIVERY-" + chequeNumber, null, null, CancellationToken);
    }

    private static async Task<LedgerEntry> RegisterAndPostDisbursementAsync(
        ISdcLedgerService sdc,
        decimal amount,
        string reference)
    {
        var entry = await sdc.RegisterPendingAsync(
            LedgerDirection.Disbursement, Money.FromDinars(amount),
            new DateOnly(2026, 12, 2), reference, null, CancellationToken);
        return await sdc.PostAsync(entry.Id, reference + "-EVIDENCE", CancellationToken);
    }

    private static async Task<LedgerEntry> RegisterAndPostDisbursementAsync(
        IOpnLedgerService opn,
        decimal amount,
        string reference)
    {
        var entry = await opn.RegisterPendingAsync(
            LedgerDirection.Disbursement, Money.FromDinars(amount),
            new DateOnly(2026, 12, 2), reference, null, CancellationToken);
        return await opn.PostAsync(entry.Id, reference + "-EVIDENCE", CancellationToken);
    }

    private static string NewDatabasePath() =>
        Path.Combine(Path.GetTempPath(), "ComptaOPN-Deposit-Settlement-Tests", Guid.NewGuid().ToString("N"), "office.db");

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
