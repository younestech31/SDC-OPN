using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class SdcAllocationHoldTests
{
    private const string Key = "Synthetic-Only-SDC-Allocation-Holds-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Hold_ReservesSourceAmount_UntilPartiallyReleased_AndRemainingIsRecalculated()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var service = new SdcClientSubledgerService(new SqliteSdcClientSubledgerRepository(database), clock);
            var client = await service.CreateClientAsync("Synthetic Hold Client", PartyType.Individual, null, CancellationToken);
            var source = await RegisterAndPostAsync(sdc, 1000m, "SYN-HOLD-SOURCE-001");

            var hold = await service.HoldReceiptAsync(
                source.Id, Money.FromDinars(400m), "Awaiting beneficiary identification", CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.HoldReceiptAsync(
                    source.Id, Money.FromDinars(400m), "Awaiting beneficiary identification", CancellationToken));

            var initial = Assert.Single(await service.ListSdcSourceAvailabilityAsync(CancellationToken));
            Assert.Equal(Money.Zero, initial.DistributedAmount);
            Assert.Equal(Money.FromDinars(400m), initial.HeldAmount);
            Assert.Equal(Money.FromDinars(600m), initial.AvailableAmount);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.AllocateReceiptAsync(
                    client.Id, source.Id, Money.FromDinars(700m),
                    new DateOnly(2026, 12, 2), "SYN-ALLOC-TOO-MUCH", null, CancellationToken));

            await service.AllocateReceiptAsync(
                client.Id, source.Id, Money.FromDinars(500m),
                new DateOnly(2026, 12, 2), "SYN-ALLOC-500", null, CancellationToken);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.AllocateReceiptAsync(
                    client.Id, source.Id, Money.FromDinars(101m),
                    new DateOnly(2026, 12, 2), "SYN-ALLOC-OVER-AVAILABLE", null, CancellationToken));

            await service.ReleaseHoldAsync(
                hold.Id, Money.FromDinars(150m), "Beneficiary confirmed for released portion", CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.ReleaseHoldAsync(
                    hold.Id, Money.FromDinars(150m), "Beneficiary confirmed for released portion", CancellationToken));

            var afterRelease = Assert.Single(await service.ListSdcSourceAvailabilityAsync(CancellationToken));
            Assert.Equal(Money.FromDinars(500m), afterRelease.DistributedAmount);
            Assert.Equal(Money.FromDinars(250m), afterRelease.HeldAmount);
            Assert.Equal(Money.FromDinars(250m), afterRelease.AvailableAmount);

            await service.AllocateReceiptAsync(
                client.Id, source.Id, Money.FromDinars(250m),
                new DateOnly(2026, 12, 2), "SYN-ALLOC-250", null, CancellationToken);

            var finalAvailability = Assert.Single(await service.ListSdcSourceAvailabilityAsync(CancellationToken));
            Assert.Equal(Money.FromDinars(750m), finalAvailability.DistributedAmount);
            Assert.Equal(Money.FromDinars(250m), finalAvailability.HeldAmount);
            Assert.Equal(Money.Zero, finalAvailability.AvailableAmount);

            var totals = await service.GetDistributionTotalsAsync(CancellationToken);
            Assert.Equal(Money.FromDinars(1000m), totals.PostedReceipts);
            Assert.Equal(Money.FromDinars(750m), totals.DistributedReceipts);
            Assert.Equal(Money.FromDinars(250m), totals.UnallocatedReceipts);
            Assert.Equal(Money.FromDinars(250m), totals.HeldReceipts);
            Assert.Equal(Money.Zero, totals.AvailableUnallocatedReceipts);

            var holdView = Assert.Single(await service.ListAllocationHoldsAsync(CancellationToken));
            Assert.Equal(hold.Id, holdView.Hold.Id);
            Assert.Equal(Money.FromDinars(150m), holdView.ReleasedAmount);
            Assert.Equal(Money.FromDinars(250m), holdView.RemainingAmount);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.ReleaseHoldAsync(
                    hold.Id, Money.FromDinars(251m), "Exceeds remaining hold", CancellationToken));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task Hold_RequiresPostedReceiptAndReason_AndExactDuplicateAllocationIsRejected()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var service = new SdcClientSubledgerService(new SqliteSdcClientSubledgerRepository(database), clock);
            var client = await service.CreateClientAsync("Synthetic Duplicate Client", PartyType.Individual, null, CancellationToken);

            var pending = await sdc.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(100m),
                new DateOnly(2026, 12, 2), "SYN-HOLD-PENDING", null, CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.HoldReceiptAsync(pending.Id, Money.FromDinars(10m), "Pending is not eligible", CancellationToken));

            var disbursement = await RegisterAndPostAsync(sdc, LedgerDirection.Disbursement, 100m, "SYN-HOLD-DISBURSEMENT");
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.HoldReceiptAsync(disbursement.Id, Money.FromDinars(10m), "Wrong direction", CancellationToken));

            var source = await RegisterAndPostAsync(sdc, 100m, "SYN-DUPLICATE-SOURCE");
            await Assert.ThrowsAsync<ArgumentException>(() =>
                service.HoldReceiptAsync(source.Id, Money.FromDinars(10m), "   ", CancellationToken));

            await service.AllocateReceiptAsync(
                client.Id, source.Id, Money.FromDinars(25m),
                new DateOnly(2026, 12, 2), "SYN-DUP-REF", "same allocation", CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.AllocateReceiptAsync(
                    client.Id, source.Id, Money.FromDinars(25m),
                    new DateOnly(2026, 12, 2), "SYN-DUP-REF", "same allocation", CancellationToken));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    private static async Task<LedgerEntry> RegisterAndPostAsync(
        ISdcLedgerService service,
        decimal dinars,
        string reference) =>
        await RegisterAndPostAsync(service, LedgerDirection.Receipt, dinars, reference);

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

    private static string NewDatabasePath() =>
        Path.Combine(Path.GetTempPath(), "ComptaOPN-SdcAllocationHold-Tests", Guid.NewGuid().ToString("N"), "office.db");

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
