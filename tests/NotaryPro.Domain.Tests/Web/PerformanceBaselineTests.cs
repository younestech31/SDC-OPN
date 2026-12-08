using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Web;

/// <summary>
/// PERF-01 regression tests. These pin the two structural costs that made
/// workspace loading slow, not a wall-clock number that depends on the machine:
///
/// 1. Every repository read used to open, decrypt and verify a new SQLCipher
///    connection (<c>Pooling=False</c> plus a cipher/legacy check per open). A
///    snapshot now runs on one warm authenticated connection, so the number of
///    encrypted connections stays flat as office data grows.
/// 2. Every settlement cheque used to cost two extra queries inside the
///    snapshot (N+1). The bulk readers must return the same event history for
///    the whole snapshot in two queries.
/// </summary>
public sealed class PerformanceBaselineTests
{
    private const string ValidPassphrase = "Synthetic-Web-Vault-Passphrase-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Snapshot_ReusesOneAuthenticatedConnection_InsteadOfOnePerRepositoryRead()
    {
        var rootDir = NewRootDirectory();
        try
        {
            using var vault = new WorkspaceVaultManager(
                Path.Combine(rootDir, "office.db"),
                Path.Combine(rootDir, "backups"));

            var (_, runtime) = await vault.InitOrUnlockAsync(ValidPassphrase, requireNewDatabase: true, CancellationToken);
            await SyntheticUatSeedService.SeedAsync(runtime, CancellationToken);

            // Warm the shared connection, then measure a full snapshot.
            _ = await WorkspaceSnapshotBuilder.BuildAsync(runtime, CancellationToken);
            var before = runtime.Database.OpenedQueryConnectionCount;

            var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, CancellationToken);
            var openedDuringSnapshot = runtime.Database.OpenedQueryConnectionCount - before;

            Assert.Equal(2, snapshot.Accounts.Count);
            Assert.NotEmpty(snapshot.OpnLedgerEntries);
            // About 30 repository reads used to open about 30 encrypted
            // connections; the whole snapshot now fits in the warm one.
            Assert.Equal(0, openedDuringSnapshot);
        }
        finally
        {
            DeleteDirectory(rootDir);
        }
    }

    [Fact]
    public async Task RepeatedRepositoryReads_DoNotReopenTheEncryptedDatabase()
    {
        var rootDir = NewRootDirectory();
        try
        {
            using var vault = new WorkspaceVaultManager(
                Path.Combine(rootDir, "office.db"),
                Path.Combine(rootDir, "backups"));

            var (_, runtime) = await vault.InitOrUnlockAsync(ValidPassphrase, requireNewDatabase: true, CancellationToken);
            await runtime.Workspace.GetFilesAsync(CancellationToken);
            var afterFirstRead = runtime.Database.OpenedQueryConnectionCount;

            for (var i = 0; i < 25; i++)
                await runtime.Workspace.GetFilesAsync(CancellationToken);

            Assert.Equal(afterFirstRead, runtime.Database.OpenedQueryConnectionCount);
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

            var (_, runtime) = await vault.InitOrUnlockAsync(ValidPassphrase, requireNewDatabase: true, CancellationToken);
            await SyntheticUatSeedService.SeedAsync(runtime, CancellationToken);

            // Prove the warm connection was authenticated against the real key.
            Assert.NotEmpty((await WorkspaceSnapshotBuilder.BuildAsync(runtime, CancellationToken)).Parties);

            await vault.LockAsync(CancellationToken);
            await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                await vault.InitOrUnlockAsync("Wrong-Synthetic-Passphrase-2026", requireNewDatabase: false, CancellationToken);
            });

            var (_, reopened) = await vault.InitOrUnlockAsync(ValidPassphrase, requireNewDatabase: false, CancellationToken);
            Assert.NotEmpty((await WorkspaceSnapshotBuilder.BuildAsync(reopened, CancellationToken)).Parties);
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

            var (_, runtime) = await vault.InitOrUnlockAsync(ValidPassphrase, requireNewDatabase: true, CancellationToken);

            // The shared synthetic fixture registers a tax verification and
            // prepares the settlement (tax + net cheques) for one SDC deposit.
            await SyntheticUatSeedService.SeedAsync(runtime, CancellationToken);

            var settlements = await runtime.DepositSettlements.ListAsync(CancellationToken);
            Assert.NotEmpty(settlements);

            var chequeIds = new List<Guid>();
            foreach (var settlement in settlements)
            {
                foreach (var cheque in await runtime.DepositSettlementRepository
                             .ListChequesAsync(settlement.Id, CancellationToken))
                {
                    chequeIds.Add(cheque.Id);
                }
            }

            Assert.NotEmpty(chequeIds);

            var bulkEvents = await runtime.DepositSettlementRepository
                .ListAllChequeEventsByChequeAsync(CancellationToken);
            var bulkBatchEvents = await runtime.DepositSettlementRepository
                .ListAllChequeBatchEventsByChequeAsync(CancellationToken);

            foreach (var chequeId in chequeIds)
            {
                var perCheque = await runtime.DepositSettlementRepository
                    .ListChequeEventsAsync(chequeId, CancellationToken);
                var perChequeBatch = await runtime.DepositSettlementRepository
                    .ListChequeBatchEventsAsync(chequeId, CancellationToken);

                Assert.Equal(
                    perCheque.Select(item => item.Id).ToArray(),
                    bulkEvents.GetValueOrDefault(chequeId, []).Select(item => item.Id).ToArray());
                Assert.Equal(
                    perChequeBatch.Select(item => item.Id).ToArray(),
                    bulkBatchEvents.GetValueOrDefault(chequeId, []).Select(item => item.Id).ToArray());
            }

            // The snapshot still renders the settled deposit with its cheques.
            var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, CancellationToken);
            var settled = snapshot.OfficeDeposits.Single(deposit => deposit.Settlement is not null);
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
