using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class CollectedLoanChequeAllocationTests
{
    private const string Key = "Synthetic-Only-Collected-Loan-Allocation-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CollectedChequeReceipt_CanBePartiallyAllocated_AndRemainingStaysAvailable()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var partyRepository = new SqliteSdcClientSubledgerRepository(database);

            var bank = Party.Create("Synthetic Integration Bank", PartyType.Organization, null, clock.UtcNow);
            var borrower = Party.Create("Synthetic Loan Borrower", PartyType.Individual, null, clock.UtcNow);
            var promoter = Party.Create("Synthetic Loan Promoter", PartyType.Organization, null, clock.UtcNow);
            await partyRepository.AddPartyAsync(bank, CancellationToken);
            await partyRepository.AddPartyAsync(borrower, CancellationToken);
            await partyRepository.AddPartyAsync(promoter, CancellationToken);

            var officeFile = OfficeFile.Create(
                "SYN-LOAN-ALLOC-FILE-001", "Synthetic loan allocation file",
                new DateOnly(2026, 12, 2), clock.UtcNow);
            await new SqliteOfficeFileRepository(database).AddAsync(officeFile, CancellationToken);

            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var incomingCheques = new IncomingLoanChequeService(
                new SqliteIncomingLoanChequeRepository(database), clock);
            var clientSubledger = new SdcClientSubledgerService(
                new SqliteSdcClientSubledgerRepository(database), clock);

            var cheque = await incomingCheques.RegisterAsync(
                bank.Id, "SYN-ALLOC-CHQ-001", new DateOnly(2026, 11, 30),
                Money.FromDinars(1000000m), Money.FromDinars(800000m), Money.FromDinars(800000m),
                borrower.Id, officeFile.Id, promoter.Id,
                "SYN-ALLOC-LOAN-001", "SYN-PROJECT-ALLOC-01", "SYN-UNIT-ALLOC-01",
                "SYN-RECEIVED-ALLOC-001", CancellationToken);

            await incomingCheques.RecordEventAsync(
                cheque.Id, IncomingLoanChequeEventType.Deposited,
                "SYN-DEPOSIT-ALLOC-001", null, null, CancellationToken);
            await incomingCheques.RecordEventAsync(
                cheque.Id, IncomingLoanChequeEventType.PendingCollection,
                "SYN-PENDING-ALLOC-001", null, null, CancellationToken);

            var sdcReceipt = await RegisterAndPostAsync(
                sdc, Money.FromDinars(800000m), "SYN-ALLOC-SDC-CREDIT-001");
            await incomingCheques.RecordEventAsync(
                cheque.Id, IncomingLoanChequeEventType.Collected,
                "SYN-COLLECTED-ALLOC-001", null, sdcReceipt.Id, CancellationToken);

            var collectedCheque = await incomingCheques.GetAsync(cheque.Id, CancellationToken);
            Assert.NotNull(collectedCheque);
            Assert.Equal(IncomingLoanChequeStatus.Collected, collectedCheque.Status);
            Assert.Equal(sdcReceipt.Id, collectedCheque.Events[^1].SdcLedgerEntryId);

            await clientSubledger.AllocateReceiptAsync(
                borrower.Id, sdcReceipt.Id, Money.FromDinars(500000m),
                new DateOnly(2026, 12, 2), "SYN-ALLOC-PART-500", "First partial allocation",
                CancellationToken, officeFile.Id, promoter.Id, null,
                "SYN-PROJECT-ALLOC-01", "SYN-UNIT-ALLOC-01");

            await clientSubledger.AllocateReceiptAsync(
                borrower.Id, sdcReceipt.Id, Money.FromDinars(200000m),
                new DateOnly(2026, 12, 3), "SYN-ALLOC-PART-200", "Second partial allocation",
                CancellationToken, officeFile.Id, promoter.Id, null,
                "SYN-PROJECT-ALLOC-01", "SYN-UNIT-ALLOC-01");

            var clientLedger = await clientSubledger.GetClientLedgerAsync(borrower.Id, CancellationToken);
            Assert.Equal(2, clientLedger.Count);
            Assert.Equal(Money.FromDinars(500000m), clientLedger[0].RunningBalance);
            Assert.Equal(Money.FromDinars(700000m), clientLedger[1].RunningBalance);
            Assert.Equal(officeFile.Id, clientLedger[0].Entry.OfficeFileId);
            Assert.Equal(promoter.Id, clientLedger[0].Entry.PromoterPartyId);
            Assert.Equal("SYN-PROJECT-ALLOC-01", clientLedger[0].Entry.ProjectReference);
            Assert.Equal("SYN-UNIT-ALLOC-01", clientLedger[0].Entry.PropertyUnitReference);

            var sourceAvailability = Assert.Single(await clientSubledger.ListSdcSourceAvailabilityAsync(CancellationToken));
            Assert.Equal(sdcReceipt.Id, sourceAvailability.Source.Id);
            Assert.Equal(Money.FromDinars(700000m), sourceAvailability.DistributedAmount);
            Assert.Equal(Money.Zero, sourceAvailability.HeldAmount);
            Assert.Equal(Money.FromDinars(100000m), sourceAvailability.AvailableAmount);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                clientSubledger.AllocateReceiptAsync(
                    borrower.Id, sdcReceipt.Id, Money.FromDinars(100001m),
                    new DateOnly(2026, 12, 2), "SYN-ALLOC-OVER", "Exceeds remaining",
                    CancellationToken, officeFile.Id, promoter.Id, null,
                    "SYN-PROJECT-ALLOC-01", "SYN-UNIT-ALLOC-01"));

            var totals = await clientSubledger.GetDistributionTotalsAsync(CancellationToken);
            Assert.Equal(Money.FromDinars(800000m), totals.PostedReceipts);
            Assert.Equal(Money.FromDinars(700000m), totals.DistributedReceipts);
            Assert.Equal(Money.FromDinars(100000m), totals.UnallocatedReceipts);
            Assert.Equal(Money.FromDinars(100000m), totals.AvailableUnallocatedReceipts);
            Assert.Equal(Money.FromDinars(800000m), await sdc.GetPostedBalanceAsync(CancellationToken));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    private static async Task<LedgerEntry> RegisterAndPostAsync(
        ISdcLedgerService service,
        Money amount,
        string reference)
    {
        var entry = await service.RegisterPendingAsync(
            LedgerDirection.Receipt, amount,
            new DateOnly(2026, 12, 2), reference, null, CancellationToken);
        return await service.PostAsync(entry.Id, reference + "-EVIDENCE", CancellationToken);
    }

    private static string NewDatabasePath() =>
        Path.Combine(Path.GetTempPath(), "ComptaOPN-CollectedLoanAllocation-Tests", Guid.NewGuid().ToString("N"), "office.db");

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
