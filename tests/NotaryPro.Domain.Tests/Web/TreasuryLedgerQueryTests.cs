using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Application.Workspace.Models;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;
using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Web;

/// <summary>
/// FIN-R05: search and paging over the full treasury ledger. The workspace
/// snapshot only carries the latest 500 entries per account while the pending
/// counter covers the whole account, so this server query is the only way to
/// reach an older pending entry.
/// </summary>
public sealed class TreasuryLedgerQueryTests
{
    private const string Key = "Synthetic-Only-Ledger-Query-Key-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string NewDatabasePath() =>
        Path.Combine(Path.GetTempPath(), "SYN-Ledger-Query-Tests", Guid.NewGuid().ToString("N"), "office.db");

    private static DateTimeOffset At(int minute) => new(2026, 12, 1, 10, minute, 0, TimeSpan.Zero);

    private sealed class TestClock(DateTimeOffset start, int stepMinutes = 1) : IClock
    {
        private int _calls;

        public DateTimeOffset UtcNow => start.AddMinutes(stepMinutes * _calls++);
    }

    private static async Task<SqliteOfficeDatabase> OpenDatabaseAsync(string path)
    {
        var database = new SqliteOfficeDatabase(path, Key);
        await database.InitializeAsync(Ct);
        return database;
    }

    private static void DeleteDatabaseFiles(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return;

        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Directory.Delete(directory, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 4)
            {
                Thread.Sleep(50);
            }
        }
    }

    [Fact]
    public async Task FullHistoryQuery_ReachesPendingEntryOutsideTheFiveHundredRowWindow()
    {
        var root = Path.Combine(Path.GetTempPath(), "SYN-Ledger-Query-Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "office.db");
            using var vault = new WorkspaceVaultManager(path, Path.Combine(root, "backups"));
            var (_, runtime) = await vault.InitOrUnlockAsync(Key, true, Ct);
            var repository = runtime.OpnLedgerRepository;

            // Seeded in one transaction: the new state is equivalent to hundreds
            // of separate registrations, without hundreds of gated round trips.
            var ancientId = Guid.NewGuid();
            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            using (var transaction = connection.BeginTransaction())
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = """
                    INSERT INTO ledger_entries
                    (id, treasury_account_id, direction, amount_centimes, occurred_on,
                     recorded_at_utc_unix_ms, status, reference, evidence_reference, posted_at_utc_unix_ms)
                    SELECT $id, id, 'Receipt', $amount, $date, $recorded, $status, $reference,
                           $evidence, $posted FROM treasury_accounts WHERE code = 'OPN';
                    """;
                command.Parameters.AddWithValue("$id", Guid.Empty);
                command.Parameters.AddWithValue("$amount", 1L);
                command.Parameters.AddWithValue("$date", "2026-01-31");
                command.Parameters.AddWithValue("$recorded", 0L);
                command.Parameters.AddWithValue("$status", "PendingEvidence");
                command.Parameters.AddWithValue("$reference", "SYN");
                command.Parameters.AddWithValue("$evidence", DBNull.Value);
                command.Parameters.AddWithValue("$posted", DBNull.Value);

                void Insert(Guid id, string date, long recorded, long amount, bool posted, string reference)
                {
                    command.Parameters["$id"].Value = id;
                    command.Parameters["$date"].Value = date;
                    command.Parameters["$recorded"].Value = recorded;
                    command.Parameters["$amount"].Value = amount;
                    command.Parameters["$status"].Value = posted ? "Posted" : "PendingEvidence";
                    command.Parameters["$reference"].Value = reference;
                    command.Parameters["$evidence"].Value = posted ? "SYN-EVIDENCE" : DBNull.Value;
                    command.Parameters["$posted"].Value = posted ? recorded + 1 : DBNull.Value;
                    Assert.Equal(1, command.ExecuteNonQuery());
                }

                Insert(Guid.NewGuid(), "2024-01-01", 1_700_000_000_000L, 10_000L, posted: true, "SYN-BASELINE");
                // 598 newer pending entries plus the ancient one are not enough to
                // fill 500 rows: the window also holds the baseline and any other
                // newest rows, so the ancient entry can never surface there.
                for (var i = 0; i < 598; i++)
                    Insert(Guid.NewGuid(), "2026-01-31", 1_800_000_000_000L + i, 1L, posted: false, $"SYN-RECENT-{i}");
                Insert(ancientId, "2019-05-06", 1_600_000_000_000L, 5_000L, posted: false, "SYN-ANCIENT-PENDING");
                transaction.Commit();
            }

            // This is the FIN-R05 defect: the counter reports 599 pending entries
            // while the 500-row window is already full of newer pending rows, so
            // 99 pending entries are counted but cannot be displayed at all.
            var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, Ct);
            Assert.DoesNotContain(snapshot.OpnLedgerEntries, entry => entry.Id == ancientId.ToString("D"));
            var opnAccount = Assert.Single(snapshot.Accounts, a => a.Code == "OPN");
            Assert.Equal(599, opnAccount.PendingCount);
            Assert.Equal(500, snapshot.OpnLedgerEntries.Count);
            Assert.Equal(500, snapshot.OpnLedgerEntries.Count(entry => entry.Status == "PendingEvidence"));

            // The server query can: it pages the full account history.
            var seen = new List<Guid>();
            for (var page = 1; page <= 10; page++)
            {
                var result = await repository.QueryAsync(
                    new TreasuryLedgerQuery(TreasuryAccountCode.OPN, Page: page, PageSize: 200), Ct);
                Assert.Equal(page, result.Page);
                Assert.Equal(600, result.TotalCount);
                Assert.Equal(599, result.TotalPendingCount);
                Assert.Equal(1, result.TotalPostedCount);
                Assert.Equal(10_000L, result.AccountPostedBalanceCentimes);
                if (result.Entries.Count == 0)
                    break;
                seen.AddRange(result.Entries.Select(entry => entry.Entry.Id));
            }

            Assert.Equal(600, seen.Count);
            Assert.Equal(seen.Count, seen.Distinct().Count());
            Assert.Contains(ancientId, seen);

            var byReference = await repository.QueryAsync(
                new TreasuryLedgerQuery(TreasuryAccountCode.OPN, Reference: "ANCIENT"), Ct);
            var match = Assert.Single(byReference.Entries);
            Assert.Equal(ancientId, match.Entry.Id);
            Assert.Equal(0L, byReference.MatchingPostedBalanceCentimes);
        }
        finally { DeleteDatabaseFiles(Path.Combine(root, "office.db")); }
    }

    [Fact]
    public async Task PagedRunningBalances_IgnorePendingRowsInTheSkippedSlice()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = await OpenDatabaseAsync(path);
            var repository = new SqliteOpnLedgerRepository(database);
            var ledger = new OpnLedgerService(repository, new TestClock(At(0)));

            // Oldest first in registration order; paging is newest-first.
            var baseEntry = await ledger.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(100m), new DateOnly(2026, 2, 1), "SYN-BASE", null, Ct);
            await ledger.PostAsync(baseEntry.Id, "SYN-EVIDENCE", Ct);
            var postedNew = await ledger.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(10m), new DateOnly(2026, 3, 1), "SYN-POSTED-NEW", null, Ct);
            await ledger.PostAsync(postedNew.Id, "SYN-EVIDENCE", Ct);
            var pending2 = await ledger.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(90m), new DateOnly(2026, 4, 1), "SYN-PENDING-2", null, Ct);
            // Registered last, so its recorded_at tie-breaker keeps it newest.
            var pending1 = await ledger.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(70m), new DateOnly(2026, 5, 1), "SYN-PENDING-1", null, Ct);

            // Order (newest first): PENDING-1, PENDING-2, POSTED-NEW, BASE.
            var first = await repository.QueryAsync(
                new TreasuryLedgerQuery(TreasuryAccountCode.OPN, Page: 1, PageSize: 2), Ct);
            var second = await repository.QueryAsync(
                new TreasuryLedgerQuery(TreasuryAccountCode.OPN, Page: 2, PageSize: 2), Ct);

            Assert.Equal(4, first.TotalCount);
            Assert.Equal(11_000L, first.AccountPostedBalanceCentimes);

            var pageOne = first.Entries.ToDictionary(entry => entry.Entry.Id);
            Assert.Equal(new[] { pending1.Id, pending2.Id }, first.Entries.Select(entry => entry.Entry.Id));
            // Pending rows never move the posted balance.
            Assert.Equal(11_000L, pageOne[pending1.Id].PreviousBalanceCentimes);
            Assert.Equal(11_000L, pageOne[pending1.Id].NewBalanceCentimes);
            Assert.Equal(11_000L, pageOne[pending2.Id].PreviousBalanceCentimes);
            Assert.Equal(11_000L, pageOne[pending2.Id].NewBalanceCentimes);

            // Page 2 must start from the 11 000 whole-account balance. Reading the
            // newest two *posted* rows instead would wrongly subtract rows that
            // belong to this page and open at 0.
            var pageTwo = second.Entries.ToDictionary(entry => entry.Entry.Id);
            Assert.Equal(new[] { postedNew.Id, baseEntry.Id }, second.Entries.Select(entry => entry.Entry.Id));
            Assert.Equal(10_000L, pageTwo[postedNew.Id].PreviousBalanceCentimes);
            Assert.Equal(11_000L, pageTwo[postedNew.Id].NewBalanceCentimes);
            Assert.Equal(0L, pageTwo[baseEntry.Id].PreviousBalanceCentimes);
            Assert.Equal(10_000L, pageTwo[baseEntry.Id].NewBalanceCentimes);

            // Continuous chain: the page boundary sits on the 11 000 balance.
            Assert.Equal(second.Entries[0].NewBalanceCentimes, first.Entries[^1].NewBalanceCentimes);
        }
        finally { DeleteDatabaseFiles(path); }
    }

    [Fact]
    public async Task FilteredQuery_ReportsNoRunningBalanceContext()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = await OpenDatabaseAsync(path);
            var repository = new SqliteOpnLedgerRepository(database);
            var ledger = new OpnLedgerService(repository, new TestClock(At(0)));

            var alpha = await ledger.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(10m), new DateOnly(2026, 1, 1), "SYN-ALPHA", null, Ct);
            await ledger.PostAsync(alpha.Id, "SYN-EVIDENCE", Ct);
            var beta = await ledger.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(50m), new DateOnly(2026, 2, 1), "SYN-BETA", null, Ct);
            await ledger.PostAsync(beta.Id, "SYN-EVIDENCE", Ct);

            var filtered = await repository.QueryAsync(
                new TreasuryLedgerQuery(TreasuryAccountCode.OPN, Reference: "BETA"), Ct);

            var only = Assert.Single(filtered.Entries);
            Assert.Equal(beta.Id, only.Entry.Id);
            Assert.Null(only.PreviousBalanceCentimes);
            Assert.Null(only.NewBalanceCentimes);
            // Totals still describe the match and the whole account.
            Assert.Equal(1, filtered.TotalCount);
            Assert.Equal(5_000L, filtered.MatchingPostedBalanceCentimes);
            Assert.Equal(6_000L, filtered.AccountPostedBalanceCentimes);

            // An unfiltered page over the same data does carry balances.
            var unfiltered = await repository.QueryAsync(new TreasuryLedgerQuery(TreasuryAccountCode.OPN), Ct);
            Assert.All(unfiltered.Entries, entry => Assert.NotNull(entry.NewBalanceCentimes));
            Assert.Equal(6_000L, unfiltered.Entries[0].NewBalanceCentimes);

            // Date range and amount filters use the same path.
            var byDate = await repository.QueryAsync(
                new TreasuryLedgerQuery(
                    TreasuryAccountCode.OPN,
                    OccurredFrom: new DateOnly(2026, 1, 15),
                    OccurredTo: new DateOnly(2026, 3, 1)), Ct);
            Assert.Equal(beta.Id, Assert.Single(byDate.Entries).Entry.Id);

            var byAmount = await repository.QueryAsync(
                new TreasuryLedgerQuery(TreasuryAccountCode.OPN, ExactAmount: Money.FromDinars(10m)), Ct);
            Assert.Equal(alpha.Id, Assert.Single(byAmount.Entries).Entry.Id);

            var byStatus = await repository.QueryAsync(
                new TreasuryLedgerQuery(TreasuryAccountCode.OPN, Status: LedgerEntryStatus.PendingEvidence), Ct);
            Assert.Empty(byStatus.Entries);
            Assert.Equal(0, byStatus.TotalCount);
        }
        finally { DeleteDatabaseFiles(path); }
    }

    [Fact]
    public async Task QueryAsync_RefusesAnotherAccountsLedger()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = await OpenDatabaseAsync(path);
            var opn = new SqliteOpnLedgerRepository(database);
            var sdc = new SqliteSdcLedgerRepository(database);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                opn.QueryAsync(new TreasuryLedgerQuery(TreasuryAccountCode.SDC), Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                sdc.QueryAsync(new TreasuryLedgerQuery(TreasuryAccountCode.OPN), Ct));
        }
        finally { DeleteDatabaseFiles(path); }
    }

    [Fact]
    public async Task PageSizeIsBoundedAndPageNumbersAreNormalized()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = await OpenDatabaseAsync(path);
            var repository = new SqliteOpnLedgerRepository(database);

            var oversized = await repository.QueryAsync(
                new TreasuryLedgerQuery(TreasuryAccountCode.OPN, PageSize: 5_000, Page: -3), Ct);
            Assert.Equal(TreasuryLedgerQueryLimits.MaxPageSize, oversized.PageSize);
            Assert.Equal(1, oversized.Page);

            var zero = await repository.QueryAsync(
                new TreasuryLedgerQuery(TreasuryAccountCode.OPN, PageSize: 0), Ct);
            Assert.Equal(TreasuryLedgerQueryLimits.DefaultPageSize, zero.PageSize);

            // A page past the end is empty, not an error, and keeps the totals.
            var beyond = await repository.QueryAsync(
                new TreasuryLedgerQuery(TreasuryAccountCode.OPN, Page: 99, PageSize: 10), Ct);
            Assert.Empty(beyond.Entries);
            Assert.Equal(0, beyond.TotalCount);

            // (page - 1) * pageSize must not overflow int: a huge page is simply
            // empty with zero balance context, never a negative SQL OFFSET.
            var huge = await repository.QueryAsync(
                new TreasuryLedgerQuery(
                    TreasuryAccountCode.OPN,
                    Page: int.MaxValue,
                    PageSize: TreasuryLedgerQueryLimits.MaxPageSize), Ct);
            Assert.Empty(huge.Entries);
            Assert.Equal(int.MaxValue, huge.Page);
            Assert.Equal(0, huge.TotalCount);
        }
        finally { DeleteDatabaseFiles(path); }
    }
}
