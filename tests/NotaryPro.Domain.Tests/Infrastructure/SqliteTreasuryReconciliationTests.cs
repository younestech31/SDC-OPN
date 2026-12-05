using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class SqliteTreasuryReconciliationTests
{
    private const string Key = "Synthetic-Only-Reconciliation-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reconciliation_ShowsUnmatchedPendingAndDifferences_WithoutChangingLedgers()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "ComptaOPN-Reconciliation-Tests",
            Guid.NewGuid().ToString("N"),
            "office.db");

        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);

            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var opn = new OpnLedgerService(new SqliteOpnLedgerRepository(database), clock);
            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var reconciliation = new TreasuryReconciliationService(
                new SqliteTreasuryReconciliationRepository(database),
                clock);

            var statement = await reconciliation.CreateStatementAsync(
                TreasuryAccountCode.OPN,
                "SYN-OPN-STATEMENT-2026-12",
                new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 31),
                Money.FromDinars(10000m),
                Money.FromDinars(13500m),
                CancellationToken);

            var opnStatements = await reconciliation.ListStatementsAsync(TreasuryAccountCode.OPN, CancellationToken);
            var sdcStatements = await reconciliation.ListStatementsAsync(TreasuryAccountCode.SDC, CancellationToken);
            Assert.Single(opnStatements);
            Assert.Empty(sdcStatements);
            Assert.Equal(statement.Id, opnStatements[0].Id);

            var lineReceipt1 = await reconciliation.AddStatementLineAsync(
                statement.Id, LedgerDirection.Receipt, Money.FromDinars(2000m),
                new DateOnly(2026, 12, 2), "SYN-BANK-001", "Synthetic receipt 1", CancellationToken);
            var lineReceipt2 = await reconciliation.AddStatementLineAsync(
                statement.Id, LedgerDirection.Receipt, Money.FromDinars(2000m),
                new DateOnly(2026, 12, 3), "SYN-BANK-002", "Synthetic receipt 2", CancellationToken);
            var lineDisbursement = await reconciliation.AddStatementLineAsync(
                statement.Id, LedgerDirection.Disbursement, Money.FromDinars(500m),
                new DateOnly(2026, 12, 4), "SYN-BANK-003", "Synthetic disbursement", CancellationToken);

            var opnReceipt1 = await RegisterAndPostAsync(opn, LedgerDirection.Receipt, 2000m, "SYN-OPN-001");
            var opnReceipt2 = await RegisterAndPostAsync(opn, LedgerDirection.Receipt, 2000m, "SYN-OPN-002");
            var opnDisbursement = await RegisterAndPostAsync(opn, LedgerDirection.Disbursement, 500m, "SYN-OPN-003");
            var unmatchedReceipt = await RegisterAndPostAsync(opn, LedgerDirection.Receipt, 300m, "SYN-OPN-004");
            var pendingReceipt = await opn.RegisterPendingAsync(
                LedgerDirection.Receipt,
                Money.FromDinars(700m),
                new DateOnly(2026, 12, 5),
                "SYN-OPN-PENDING-001",
                "Pending evidence only",
                CancellationToken);
            var sdcReceipt = await RegisterAndPostAsync(sdc, LedgerDirection.Receipt, 99999m, "SYN-SDC-ONLY-001");

            var beforeMatching = await reconciliation.GetSummaryAsync(statement.Id, CancellationToken);
            Assert.Equal(Money.FromDinars(13500m), beforeMatching.CalculatedStatementClosingBalance);
            Assert.Equal(Money.FromDinars(13800m), beforeMatching.CalculatedLedgerClosingBalance);
            Assert.Equal(Money.FromDinars(-300m), beforeMatching.Difference);
            Assert.Equal(Money.Zero, beforeMatching.StatementArithmeticDifference);
            Assert.Equal(3, beforeMatching.UnmatchedStatementLines.Count);
            Assert.Equal(4, beforeMatching.UnmatchedPostedLedgerEntries.Count);
            Assert.Single(beforeMatching.PendingLedgerEntries);
            Assert.Contains(beforeMatching.UnmatchedPostedLedgerEntries, entry => entry.Id == unmatchedReceipt.Id);
            Assert.DoesNotContain(beforeMatching.UnmatchedPostedLedgerEntries, entry => entry.Id == sdcReceipt.Id);
            Assert.Contains(beforeMatching.PendingLedgerEntries, entry => entry.Id == pendingReceipt.Id);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                reconciliation.MatchStatementLineAsync(lineReceipt1.Id, sdcReceipt.Id, CancellationToken));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                reconciliation.MatchStatementLineAsync(lineReceipt1.Id, pendingReceipt.Id, CancellationToken));

            await reconciliation.MatchStatementLineAsync(lineReceipt1.Id, opnReceipt1.Id, CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                reconciliation.MatchStatementLineAsync(lineReceipt2.Id, opnReceipt1.Id, CancellationToken));
            await reconciliation.MatchStatementLineAsync(lineReceipt2.Id, opnReceipt2.Id, CancellationToken);
            await reconciliation.MatchStatementLineAsync(lineDisbursement.Id, opnDisbursement.Id, CancellationToken);

            var afterMatching = await reconciliation.GetSummaryAsync(statement.Id, CancellationToken);
            Assert.Equal(3, afterMatching.MatchedStatementLines.Count);
            Assert.Empty(afterMatching.UnmatchedStatementLines);
            Assert.Single(afterMatching.UnmatchedPostedLedgerEntries);
            Assert.Single(afterMatching.PendingLedgerEntries);
            Assert.Equal(Money.FromDinars(-300m), afterMatching.Difference);

            // Matching is informational only: no entry or account balance is adjusted.
            Assert.Equal(Money.FromDinars(3800m), await opn.GetPostedBalanceAsync(CancellationToken));
            Assert.Equal(Money.FromDinars(99999m), await sdc.GetPostedBalanceAsync(CancellationToken));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public void StatementLine_CannotBeCreatedOutsideItsStatementPeriod()
    {
        var statement = TreasuryStatement.Create(
            Guid.NewGuid(),
            "SYN-STATEMENT-001",
            new DateOnly(2026, 12, 1),
            new DateOnly(2026, 12, 31),
            Money.Zero,
            Money.Zero,
            DateTimeOffset.UtcNow);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            TreasuryStatementLine.Create(
                statement,
                LedgerDirection.Receipt,
                Money.FromDinars(100m),
                new DateOnly(2027, 1, 1),
                "SYN-OUT-OF-PERIOD",
                null));
    }

    private static async Task<LedgerEntry> RegisterAndPostAsync(
        IOpnLedgerService service,
        LedgerDirection direction,
        decimal dinars,
        string reference)
    {
        var entry = await service.RegisterPendingAsync(
            direction,
            Money.FromDinars(dinars),
            new DateOnly(2026, 12, 2),
            reference,
            null,
            CancellationToken);
        return await service.PostAsync(entry.Id, reference + "-EVIDENCE", CancellationToken);
    }

    private static async Task<LedgerEntry> RegisterAndPostAsync(
        ISdcLedgerService service,
        LedgerDirection direction,
        decimal dinars,
        string reference)
    {
        var entry = await service.RegisterPendingAsync(
            direction,
            Money.FromDinars(dinars),
            new DateOnly(2026, 12, 2),
            reference,
            null,
            CancellationToken);
        return await service.PostAsync(entry.Id, reference + "-EVIDENCE", CancellationToken);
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
