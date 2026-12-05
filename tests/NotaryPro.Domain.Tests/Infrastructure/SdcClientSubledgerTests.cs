using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class SdcClientSubledgerTests
{
    private const string Key = "Synthetic-Only-SDC-Client-Subledger-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ClientLedger_IsChronological_AndDistributionTotalsExposeUnallocatedAmounts()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var opn = new OpnLedgerService(new SqliteOpnLedgerRepository(database), clock);
            var repository = new SqliteSdcClientSubledgerRepository(database);
            var service = new SdcClientSubledgerService(repository, clock);
            var roleRepository = new SqlitePartyFileRoleRepository(database);

            var clientA = await service.CreateClientAsync("Synthetic Client A", PartyType.Individual, null, CancellationToken);
            var clientB = await service.CreateClientAsync("Synthetic Client B", PartyType.Organization, "Synthetic notes", CancellationToken);
            var promoter = Party.Create("Synthetic Promoter", PartyType.Organization, null, clock.UtcNow);
            var rightsHolder = Party.Create("Synthetic Rights Holder", PartyType.Individual, null, clock.UtcNow);
            await repository.AddPartyAsync(promoter, CancellationToken);
            await repository.AddPartyAsync(rightsHolder, CancellationToken);
            var officeFiles = new SqliteOfficeFileRepository(database);
            var officeFile = OfficeFile.Create(
                "SYN-CLIENT-FILE-001", "Synthetic client file",
                new DateOnly(2026, 12, 2), clock.UtcNow);
            await officeFiles.AddAsync(officeFile, CancellationToken);

            var receipt = await RegisterAndPostAsync(sdc, LedgerDirection.Receipt, 1000m, "SYN-SDC-RECEIPT-001");
            var payment = await RegisterAndPostAsync(sdc, LedgerDirection.Disbursement, 300m, "SYN-SDC-PAYMENT-001");
            _ = await RegisterAndPostAsync(opn, LedgerDirection.Receipt, 5000m, "SYN-OPN-ONLY-001");

            var allocationA = await service.AllocateReceiptAsync(
                clientA.Id, receipt.Id, Money.FromDinars(600m),
                new DateOnly(2026, 12, 2), "SYN-ALLOC-A", "First allocation",
                CancellationToken, officeFile.Id, promoter.Id, rightsHolder.Id,
                "SYN-PROJECT-01", "SYN-UNIT-01");
            var allocationB = await service.AllocateReceiptAsync(
                clientB.Id, receipt.Id, Money.FromDinars(300m),
                new DateOnly(2026, 12, 3), "SYN-ALLOC-B", "Second allocation", CancellationToken);
            var paymentA = await service.RecordPaymentAsync(
                clientA.Id, payment.Id, Money.FromDinars(200m),
                new DateOnly(2026, 12, 4), "SYN-PAY-A", "Client payment", CancellationToken);
            var correction = await service.CorrectEntryAsync(
                allocationA.Id, Money.FromDinars(100m),
                new DateOnly(2026, 12, 5), "Synthetic correction reason", CancellationToken);

            var ledgerA = await service.GetClientLedgerAsync(clientA.Id, CancellationToken);
            Assert.Equal(3, ledgerA.Count);
            Assert.Equal(
                new[] { allocationA.Id, paymentA.Id, correction.Id },
                ledgerA.Select(line => line.Entry.Id).ToArray());
            Assert.Equal(
                new[] { Money.FromDinars(600m), Money.FromDinars(400m), Money.FromDinars(300m) },
                ledgerA.Select(line => line.RunningBalance).ToArray());
            Assert.Equal(officeFile.Id, ledgerA[0].Entry.OfficeFileId);
            Assert.Equal(promoter.Id, ledgerA[0].Entry.PromoterPartyId);
            Assert.Equal(rightsHolder.Id, ledgerA[0].Entry.RightsHolderPartyId);
            Assert.Equal("SYN-PROJECT-01", ledgerA[0].Entry.ProjectReference);
            Assert.Equal("SYN-UNIT-01", ledgerA[0].Entry.PropertyUnitReference);
            Assert.Equal(officeFile.Id, ledgerA[2].Entry.OfficeFileId);
            Assert.Equal(promoter.Id, ledgerA[2].Entry.PromoterPartyId);
            Assert.Equal(rightsHolder.Id, ledgerA[2].Entry.RightsHolderPartyId);
            Assert.Equal("SYN-PROJECT-01", ledgerA[2].Entry.ProjectReference);
            Assert.Equal("SYN-UNIT-01", ledgerA[2].Entry.PropertyUnitReference);

            var fileRoles = await roleRepository.ListByFileAsync(officeFile.Id, CancellationToken);
            Assert.Contains(fileRoles, role => role.PartyId == clientA.Id && role.Role == PartyFileRoleType.Client);
            Assert.Contains(fileRoles, role => role.PartyId == promoter.Id && role.Role == PartyFileRoleType.Promoter);
            Assert.Contains(fileRoles, role => role.PartyId == rightsHolder.Id && role.Role == PartyFileRoleType.RightsHolder);

            var totals = await service.GetDistributionTotalsAsync(CancellationToken);
            Assert.Equal(Money.FromDinars(1000m), totals.PostedReceipts);
            Assert.Equal(Money.FromDinars(800m), totals.DistributedReceipts);
            Assert.Equal(Money.FromDinars(200m), totals.UnallocatedReceipts);
            Assert.Equal(Money.FromDinars(300m), totals.PostedDisbursements);
            Assert.Equal(Money.FromDinars(200m), totals.DistributedDisbursements);
            Assert.Equal(Money.FromDinars(100m), totals.UnallocatedDisbursements);
            Assert.Equal(Money.FromDinars(600m), totals.TotalClientBalances);

            var clients = await service.ListClientsAsync(CancellationToken);
            Assert.Equal(4, clients.Count);
            Assert.Contains(clients, party => party.Id == clientA.Id);
            Assert.Contains(clients, party => party.Id == clientB.Id);
            Assert.Contains(clients, party => party.Id == promoter.Id);
            Assert.Contains(clients, party => party.Id == rightsHolder.Id);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task AllocationAndPayment_CannotExceedPostedSourceOrUseWrongMovementType()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var service = new SdcClientSubledgerService(new SqliteSdcClientSubledgerRepository(database), clock);
            var client = await service.CreateClientAsync("Synthetic Client", PartyType.Individual, null, CancellationToken);
            var receipt = await RegisterAndPostAsync(sdc, LedgerDirection.Receipt, 100m, "SYN-RECEIPT-100");
            var payment = await RegisterAndPostAsync(sdc, LedgerDirection.Disbursement, 50m, "SYN-PAYMENT-050");

            await service.AllocateReceiptAsync(
                client.Id, receipt.Id, Money.FromDinars(70m),
                new DateOnly(2026, 12, 2), null, null, CancellationToken);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.AllocateReceiptAsync(
                    client.Id, receipt.Id, Money.FromDinars(31m),
                    new DateOnly(2026, 12, 2), null, null, CancellationToken));

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.AllocateReceiptAsync(
                    client.Id, payment.Id, Money.FromDinars(10m),
                    new DateOnly(2026, 12, 2), null, null, CancellationToken));

            await service.RecordPaymentAsync(
                client.Id, payment.Id, Money.FromDinars(50m),
                new DateOnly(2026, 12, 2), null, null, CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RecordPaymentAsync(
                    client.Id, payment.Id, Money.FromDinars(1m),
                    new DateOnly(2026, 12, 2), null, null, CancellationToken));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task PendingOrOtherAccountMovements_CannotBeDistributedToSdcClient()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var opn = new OpnLedgerService(new SqliteOpnLedgerRepository(database), clock);
            var service = new SdcClientSubledgerService(new SqliteSdcClientSubledgerRepository(database), clock);
            var client = await service.CreateClientAsync("Synthetic Client", PartyType.Individual, null, CancellationToken);

            var pending = await sdc.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(25m),
                new DateOnly(2026, 12, 2), "SYN-PENDING", null, CancellationToken);
            var postedSdcReceipt = await RegisterAndPostAsync(sdc, LedgerDirection.Receipt, 25m, "SYN-SDC-POSTED");
            var opnReceipt = await RegisterAndPostAsync(opn, LedgerDirection.Receipt, 25m, "SYN-OPN-RECEIPT");

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.AllocateReceiptAsync(
                    client.Id, pending.Id, Money.FromDinars(10m),
                    new DateOnly(2026, 12, 2), null, null, CancellationToken));
            await Assert.ThrowsAsync<KeyNotFoundException>(() =>
                service.AllocateReceiptAsync(
                    client.Id, opnReceipt.Id, Money.FromDinars(10m),
                    new DateOnly(2026, 12, 2), null, null, CancellationToken));
            await Assert.ThrowsAsync<KeyNotFoundException>(() =>
                service.AllocateReceiptAsync(
                    client.Id, postedSdcReceipt.Id, Money.FromDinars(10m),
                    new DateOnly(2026, 12, 2), null, null,
                    CancellationToken, Guid.NewGuid()));
            var totals = await service.GetDistributionTotalsAsync(CancellationToken);
            Assert.Equal(Money.Zero, totals.DistributedReceipts);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task Corrections_ArePartialReversals_AndCannotExceedOriginalRemainder()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var service = new SdcClientSubledgerService(new SqliteSdcClientSubledgerRepository(database), clock);
            var client = await service.CreateClientAsync("Synthetic Client", PartyType.Individual, null, CancellationToken);
            var receipt = await RegisterAndPostAsync(sdc, LedgerDirection.Receipt, 100m, "SYN-CORRECTION-SOURCE");
            var allocation = await service.AllocateReceiptAsync(
                client.Id, receipt.Id, Money.FromDinars(80m),
                new DateOnly(2026, 12, 2), null, null, CancellationToken);

            await service.CorrectEntryAsync(
                allocation.Id, Money.FromDinars(30m),
                new DateOnly(2026, 12, 3), "First synthetic reversal", CancellationToken);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.CorrectEntryAsync(
                    allocation.Id, Money.FromDinars(51m),
                    new DateOnly(2026, 12, 4), "Exceeds remaining original amount", CancellationToken));

            var totals = await service.GetDistributionTotalsAsync(CancellationToken);
            Assert.Equal(Money.FromDinars(50m), totals.DistributedReceipts);
            Assert.Equal(Money.FromDinars(50m), totals.UnallocatedReceipts);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    private static async Task<LedgerEntry> RegisterAndPostAsync(
        ISdcLedgerService service,
        LedgerDirection direction,
        decimal dinars,
        string reference)
    {
        var entry = await service.RegisterPendingAsync(
            direction, Money.FromDinars(dinars),
            new DateOnly(2026, 12, 2), reference, null, CancellationToken);
        return await service.PostAsync(entry.Id, reference + "-EVIDENCE", CancellationToken);
    }

    private static async Task<LedgerEntry> RegisterAndPostAsync(
        IOpnLedgerService service,
        LedgerDirection direction,
        decimal dinars,
        string reference)
    {
        var entry = await service.RegisterPendingAsync(
            direction, Money.FromDinars(dinars),
            new DateOnly(2026, 12, 2), reference, null, CancellationToken);
        return await service.PostAsync(entry.Id, reference + "-EVIDENCE", CancellationToken);
    }

    private static string NewDatabasePath() =>
        Path.Combine(Path.GetTempPath(), "ComptaOPN-SdcClientSubledger-Tests", Guid.NewGuid().ToString("N"), "office.db");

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
