using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class SqliteSdcLedgerRepositoryTests
{
    private const string Key = "Synthetic-Only-SDC-Ledger-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SdcLedger_OnlyPostsOnEvidence_AndKeepsBalanceSeparateFromOpn()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "ComptaOPN-SDC-Ledger-Tests",
            Guid.NewGuid().ToString("N"),
            "office.db");

        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);

            var opnRepository = new SqliteOpnLedgerRepository(database);
            var sdcRepository = new SqliteSdcLedgerRepository(database);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 11, 0, 0, TimeSpan.Zero));
            var opn = new OpnLedgerService(opnRepository, clock);
            var sdc = new SdcLedgerService(sdcRepository, clock);

            var opnReceipt = await opn.RegisterPendingAsync(
                LedgerDirection.Receipt,
                Money.FromDinars(1000m),
                new DateOnly(2026, 12, 2),
                "SYN-OPN-ONLY-001",
                null,
                CancellationToken);

            var sdcChequeReceipt = await sdc.RegisterPendingAsync(
                LedgerDirection.Receipt,
                Money.FromDinars(250000m),
                new DateOnly(2026, 12, 2),
                "SYN-SDC-CHEQUE-001",
                "Synthetic bank-loan cheque; not yet collected",
                CancellationToken);

            Assert.Equal(0L, (await sdc.GetPostedBalanceAsync(CancellationToken)).Centimes);
            Assert.Equal(0L, (await opn.GetPostedBalanceAsync(CancellationToken)).Centimes);
            Assert.Null(await opnRepository.GetByIdAsync(sdcChequeReceipt.Id, CancellationToken));
            Assert.Null(await sdcRepository.GetByIdAsync(opnReceipt.Id, CancellationToken));

            await sdc.PostAsync(
                sdcChequeReceipt.Id,
                "SYN-SDC-STATEMENT-CREDIT-001",
                CancellationToken);

            Assert.Equal(25000000L, (await sdc.GetPostedBalanceAsync(CancellationToken)).Centimes);
            Assert.Equal(0L, (await opn.GetPostedBalanceAsync(CancellationToken)).Centimes);

            await opn.PostAsync(opnReceipt.Id, "SYN-OPN-RECEIPT-EVIDENCE-001", CancellationToken);

            Assert.Equal(25000000L, (await sdc.GetPostedBalanceAsync(CancellationToken)).Centimes);
            Assert.Equal(100000L, (await opn.GetPostedBalanceAsync(CancellationToken)).Centimes);

            var sdcEntries = await sdc.ListRecentAsync(10, CancellationToken);
            Assert.Single(sdcEntries);
            Assert.Equal("SYN-SDC-STATEMENT-CREDIT-001", sdcEntries[0].EvidenceReference);
            Assert.Equal(LedgerEntryStatus.Posted, sdcEntries[0].Status);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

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
