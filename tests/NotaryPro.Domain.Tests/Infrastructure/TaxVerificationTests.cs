using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class TaxVerificationTests
{
    private const string Key = "Synthetic-Only-Tax-Verification-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TaxDocument_StoresExactDebtAndTaxOffice_AndMovesDepositOutOfPendingStatus()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var parties = new SqliteSdcClientSubledgerRepository(database);
            var depositor = Party.Create("Synthetic Tax Depositor", PartyType.Individual, null, clock.UtcNow);
            var rightsHolder = Party.Create("Synthetic Tax Rights Holder", PartyType.Individual, null, clock.UtcNow);
            var beneficiary = Party.Create("Synthetic Tax Beneficiary", PartyType.Individual, null, clock.UtcNow);
            var taxOffice = Party.Create("Synthetic Tax Collector", PartyType.Organization, null, clock.UtcNow);
            foreach (var party in new[] { depositor, rightsHolder, beneficiary, taxOffice })
                await parties.AddPartyAsync(party, CancellationToken);

            var file = OfficeFile.Create(
                "SYN-TAX-FILE-001", "Synthetic tax verification file",
                new DateOnly(2026, 12, 2), clock.UtcNow);
            await new SqliteOfficeFileRepository(database).AddAsync(file, CancellationToken);

            var opnLedger = new OpnLedgerService(new SqliteOpnLedgerRepository(database), clock);
            var sdcLedger = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var depositService = new OfficeDepositService(
                new SqliteOfficeDepositRepository(database), clock);
            var taxRepository = new SqliteTaxVerificationRepository(database);
            var taxService = new TaxVerificationService(
                new SqliteOfficeDepositRepository(database), taxRepository, clock);

            var sourceReceipt = await sdcLedger.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(250000m),
                new DateOnly(2026, 11, 28), "SYN-TAX-SOURCE-001", null, CancellationToken);
            await sdcLedger.PostAsync(sourceReceipt.Id, "SYN-TAX-SOURCE-EVIDENCE-001", CancellationToken);
            var sdcBalanceBeforeDeposit = await sdcLedger.GetPostedBalanceAsync(CancellationToken);
            var deposit = await depositService.RegisterDepositAsync(
                TreasuryAccountCode.SDC, file.Id, depositor.Id, rightsHolder.Id, beneficiary.Id,
                Money.FromDinars(250000m), new DateOnly(2026, 11, 28),
                "SYN-TAX-DEPOSIT-001", "Synthetic deposit awaiting tax document",
                CancellationToken, sourceReceipt.Id);

            Assert.Equal(OfficeDepositStatus.PendingTaxVerification, deposit.Status);
            Assert.Null(await taxService.GetByDepositIdAsync(deposit.Id, CancellationToken));

            var verification = await taxService.RegisterAsync(
                deposit.Id, "SYN-TAX-DOC-001", new DateOnly(2026, 12, 1),
                taxOffice.Id, Money.FromDinars(12500m),
                "Exact amount transcribed from synthetic tax document", CancellationToken);

            Assert.Equal(Money.FromDinars(12500m), verification.DocumentedDebtAmount);
            Assert.Equal("SYN-TAX-DOC-001", verification.DocumentReference);
            Assert.Equal(taxOffice.Id, verification.TaxOfficePartyId);

            var updatedDeposit = await depositService.GetAsync(deposit.Id, CancellationToken);
            Assert.NotNull(updatedDeposit);
            Assert.Equal(OfficeDepositStatus.TaxVerified, updatedDeposit.Status);

            var storedVerification = await taxService.GetByDepositIdAsync(deposit.Id, CancellationToken);
            Assert.NotNull(storedVerification);
            Assert.Equal(verification.Id, storedVerification.Id);
            Assert.Equal(verification.DocumentedDebtAmount, storedVerification.DocumentedDebtAmount);

            var roles = await new SqlitePartyFileRoleRepository(database).ListByFileAsync(file.Id, CancellationToken);
            Assert.Contains(roles, item => item.PartyId == taxOffice.Id && item.Role == PartyFileRoleType.TaxCollector);

            Assert.Equal(Money.Zero, await opnLedger.GetPostedBalanceAsync(CancellationToken));
            Assert.Equal(sdcBalanceBeforeDeposit, await sdcLedger.GetPostedBalanceAsync(CancellationToken));

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                taxService.RegisterAsync(
                    deposit.Id, "SYN-TAX-DOC-DUP", new DateOnly(2026, 12, 2),
                    taxOffice.Id, Money.FromDinars(12500m), null, CancellationToken));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task ZeroDocumentedDebt_IsAcceptedAndPreservedWithoutCreatingATaxMovement()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var parties = new SqliteSdcClientSubledgerRepository(database);
            var depositor = Party.Create("Synthetic No-Debt Depositor", PartyType.Individual, null, clock.UtcNow);
            var rightsHolder = Party.Create("Synthetic No-Debt Rights Holder", PartyType.Individual, null, clock.UtcNow);
            var taxOffice = Party.Create("Synthetic No-Debt Tax Office", PartyType.Organization, null, clock.UtcNow);
            foreach (var party in new[] { depositor, rightsHolder, taxOffice })
                await parties.AddPartyAsync(party, CancellationToken);
            var file = OfficeFile.Create(
                "SYN-TAX-FILE-002", "Synthetic no-debt file",
                new DateOnly(2026, 12, 2), clock.UtcNow);
            await new SqliteOfficeFileRepository(database).AddAsync(file, CancellationToken);

            var deposits = new OfficeDepositService(new SqliteOfficeDepositRepository(database), clock);
            var sdcLedger = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var taxService = new TaxVerificationService(
                new SqliteOfficeDepositRepository(database),
                new SqliteTaxVerificationRepository(database), clock);

            var deposit = await deposits.RegisterDepositAsync(
                TreasuryAccountCode.OPN, file.Id, depositor.Id, rightsHolder.Id, null,
                Money.FromDinars(50000m), new DateOnly(2026, 12, 2),
                "SYN-NO-DEBT-DEPOSIT", null, CancellationToken);
            var verification = await taxService.RegisterAsync(
                deposit.Id, "SYN-NO-DEBT-DOC", new DateOnly(2026, 12, 2),
                taxOffice.Id, Money.Zero, "The document states no tax debt.", CancellationToken);

            Assert.Equal(Money.Zero, verification.DocumentedDebtAmount);
            Assert.Equal(OfficeDepositStatus.TaxVerified,
                (await deposits.GetAsync(deposit.Id, CancellationToken))?.Status);
            Assert.Single(await taxService.ListAsync(CancellationToken));
            Assert.Equal(Money.Zero, await sdcLedger.GetPostedBalanceAsync(CancellationToken));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task TaxVerification_RejectsNegativeDebtAndUnknownTaxOffice()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var parties = new SqliteSdcClientSubledgerRepository(database);
            var depositor = Party.Create("Synthetic Invalid Tax Depositor", PartyType.Individual, null, clock.UtcNow);
            var rightsHolder = Party.Create("Synthetic Invalid Tax Rights Holder", PartyType.Individual, null, clock.UtcNow);
            await parties.AddPartyAsync(depositor, CancellationToken);
            await parties.AddPartyAsync(rightsHolder, CancellationToken);
            var file = OfficeFile.Create(
                "SYN-TAX-FILE-003", "Synthetic invalid tax file",
                new DateOnly(2026, 12, 2), clock.UtcNow);
            await new SqliteOfficeFileRepository(database).AddAsync(file, CancellationToken);

            var deposits = new OfficeDepositService(new SqliteOfficeDepositRepository(database), clock);
            var taxService = new TaxVerificationService(
                new SqliteOfficeDepositRepository(database),
                new SqliteTaxVerificationRepository(database), clock);
            var sdcLedger = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var sourceReceipt = await sdcLedger.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(100m),
                new DateOnly(2026, 12, 2), "SYN-INVALID-TAX-SOURCE", null, CancellationToken);
            await sdcLedger.PostAsync(sourceReceipt.Id, "SYN-INVALID-TAX-SOURCE-EVIDENCE", CancellationToken);
            var deposit = await deposits.RegisterDepositAsync(
                TreasuryAccountCode.SDC, file.Id, depositor.Id, rightsHolder.Id, null,
                Money.FromDinars(100m), new DateOnly(2026, 12, 2),
                "SYN-INVALID-TAX-DEPOSIT", null, CancellationToken, sourceReceipt.Id);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                taxService.RegisterAsync(
                    deposit.Id, "SYN-NEGATIVE-TAX", new DateOnly(2026, 12, 2),
                    Guid.NewGuid(), Money.FromDinars(-1m), null, CancellationToken));

            await Assert.ThrowsAsync<KeyNotFoundException>(() =>
                taxService.RegisterAsync(
                    deposit.Id, "SYN-UNKNOWN-TAX-OFFICE", new DateOnly(2026, 12, 2),
                    Guid.NewGuid(), Money.FromDinars(10m), null, CancellationToken));

            Assert.Equal(OfficeDepositStatus.PendingTaxVerification,
                (await deposits.GetAsync(deposit.Id, CancellationToken))?.Status);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    private static string NewDatabasePath() =>
        Path.Combine(Path.GetTempPath(), "ComptaOPN-TaxVerification-Tests", Guid.NewGuid().ToString("N"), "office.db");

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
