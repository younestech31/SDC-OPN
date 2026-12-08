using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Web;

/// <summary>
/// PERF-01 regression tests. These pin the two structural costs that made
/// workspace loading slow, not a wall-clock number that depends on the machine:
///
/// 1. Every repository read used to open, decrypt and verify a new SQLCipher
///    connection (<c>Pooling=False</c> plus a cipher/legacy check per open). A
///    snapshot now runs on one authenticated scope connection, so the number of
///    encrypted connections stays flat as office data grows.
/// 2. Every settlement cheque used to cost two extra queries inside the
///    snapshot (N+1). The bulk readers must return the same event history for
///    the whole snapshot in two queries.
/// </summary>
public sealed class PerformanceBaselineTests
{
    private const string ValidPassphrase = "Synthetic-Web-Vault-Passphrase-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Snapshot_UsesOneAuthenticatedConnection_InsteadOfOnePerRepositoryRead()
    {
        var rootDir = NewRootDirectory();
        try
        {
            using var vault = new WorkspaceVaultManager(
                Path.Combine(rootDir, "office.db"),
                Path.Combine(rootDir, "backups"));

            var (_, runtime) = await vault.InitOrUnlockAsync(ValidPassphrase, requireNewDatabase: true, Ct);
            await SyntheticUatSeedService.SeedAsync(runtime, Ct);

            var before = runtime.Database.OpenedQueryConnectionCount;
            var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, Ct);
            var openedDuringSnapshot = runtime.Database.OpenedQueryConnectionCount - before;

            Assert.Equal(2, snapshot.Accounts.Count);
            Assert.NotEmpty(snapshot.OpnLedgerEntries);
            // About 30 repository reads used to open about 30 encrypted
            // connections. The whole snapshot must open exactly one, and it
            // must be opened by the snapshot itself.
            Assert.Equal(1, openedDuringSnapshot);
            Assert.Contains(
                runtime.Database.OpenedQueryConnectionSites.Keys,
                site => site.Contains("WorkspaceSnapshotBuilder", StringComparison.Ordinal));
        }
        finally
        {
            DeleteDirectory(rootDir);
        }
    }

    [Fact]
    public async Task ManyRepositoryReads_InsideOneScope_OpenTheEncryptedDatabaseOnce()
    {
        var rootDir = NewRootDirectory();
        try
        {
            using var vault = new WorkspaceVaultManager(
                Path.Combine(rootDir, "office.db"),
                Path.Combine(rootDir, "backups"));

            var (_, runtime) = await vault.InitOrUnlockAsync(ValidPassphrase, requireNewDatabase: true, Ct);
            var before = runtime.Database.OpenedQueryConnectionCount;

            await runtime.Database.WithSharedConnectionAsync(async token =>
            {
                for (var i = 0; i < 25; i++)
                    _ = await runtime.Workspace.GetFilesAsync(token);
            }, Ct);

            Assert.Equal(1, runtime.Database.OpenedQueryConnectionCount - before);
        }
        finally
        {
            DeleteDirectory(rootDir);
        }
    }

    [Fact]
    public async Task ScopeConnection_IsClosedWhenTheScopeEnds()
    {
        var rootDir = NewRootDirectory();
        try
        {
            var databasePath = Path.Combine(rootDir, "office.db");
            using (var vault = new WorkspaceVaultManager(
                       databasePath,
                       Path.Combine(rootDir, "backups")))
            {
                var (_, runtime) = await vault.InitOrUnlockAsync(ValidPassphrase, requireNewDatabase: true, Ct);
                _ = await WorkspaceSnapshotBuilder.BuildAsync(runtime, Ct);

                // No native SQLCipher handle may survive the scope, otherwise
                // backup, restore, rekey and operator file moves can collide.
                using var move = new FileStream(
                    databasePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }
        }
        finally
        {
            DeleteDirectory(rootDir);
        }
    }

    [Fact]
    public async Task VaultLockAndReopen_StillRefusesTheWrongKey_AfterConnectionReuse()
    {
        var rootDir = NewRootDirectory();
        try
        {
            using var vault = new WorkspaceVaultManager(
                Path.Combine(rootDir, "office.db"),
                Path.Combine(rootDir, "backups"));

            var (_, runtime) = await vault.InitOrUnlockAsync(ValidPassphrase, requireNewDatabase: true, Ct);
            await SyntheticUatSeedService.SeedAsync(runtime, Ct);

            // Prove the scope connection was authenticated against the real key.
            Assert.NotEmpty((await WorkspaceSnapshotBuilder.BuildAsync(runtime, Ct)).Parties);

            await vault.LockAsync(Ct);
            await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                await vault.InitOrUnlockAsync("Wrong-Synthetic-Passphrase-2026", requireNewDatabase: false, Ct);
            });

            var (_, reopened) = await vault.InitOrUnlockAsync(ValidPassphrase, requireNewDatabase: false, Ct);
            Assert.NotEmpty((await WorkspaceSnapshotBuilder.BuildAsync(reopened, Ct)).Parties);
        }
        finally
        {
            DeleteDirectory(rootDir);
        }
    }

    [Fact]
    public async Task BulkChequeEventReaders_MatchThePerChequeReads_ForTheWholeSnapshot()
    {
        var rootDir = NewRootDirectory();
        try
        {
            using var vault = new WorkspaceVaultManager(
                Path.Combine(rootDir, "office.db"),
                Path.Combine(rootDir, "backups"));

            var (_, runtime) = await vault.InitOrUnlockAsync(ValidPassphrase, requireNewDatabase: true, Ct);

            // The shared synthetic fixture registers a tax verification and
            // prepares the settlement (tax + net cheques) for one SDC deposit.
            await SyntheticUatSeedService.SeedAsync(runtime, Ct);

            var settlements = await runtime.DepositSettlements.ListAsync(Ct);
            Assert.NotEmpty(settlements);

            var chequeIds = new List<Guid>();
            foreach (var settlement in settlements)
            {
                foreach (var cheque in settlement.Cheques)
                    chequeIds.Add(cheque.Cheque.Id);
            }

            Assert.NotEmpty(chequeIds);

            var bulkEvents = await runtime.DepositSettlementRepository
                .ListAllChequeEventsByChequeAsync(Ct);
            var bulkBatchEvents = await runtime.DepositSettlementRepository
                .ListAllChequeBatchEventsByChequeAsync(Ct);

            foreach (var chequeId in chequeIds)
            {
                var perCheque = await runtime.DepositSettlementRepository
                    .ListChequeEventsAsync(chequeId, Ct);
                var perChequeBatch = await runtime.DepositSettlementRepository
                    .ListChequeBatchEventsAsync(chequeId, Ct);

                Assert.Equal(
                    perCheque.Select(item => item.Id).ToArray(),
                    (bulkEvents.TryGetValue(chequeId, out var expectedEvents) ? expectedEvents : [])
                        .Select(item => item.Id).ToArray());
                Assert.Equal(
                    perChequeBatch.Select(item => item.Id).ToArray(),
                    (bulkBatchEvents.TryGetValue(chequeId, out var expectedBatchEvents) ? expectedBatchEvents : [])
                        .Select(item => item.Id).ToArray());
            }

            // The snapshot still renders the settled deposit with its cheques.
            var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, Ct);
            var settled = snapshot.OfficeDeposits.First(deposit => deposit.Settlement is not null);
            Assert.NotEmpty(settled.Settlement!.Cheques);
        }
        finally
        {
            DeleteDirectory(rootDir);
        }
    }

    private static string NewRootDirectory()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), "ComptaOPN-Perf-Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rootDir);
        return rootDir;
    }

    private static void DeleteDirectory(string rootDir)
    {
        try
        {
            if (Directory.Exists(rootDir))
                Directory.Delete(rootDir, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup of synthetic test files.
        }
    }
}
