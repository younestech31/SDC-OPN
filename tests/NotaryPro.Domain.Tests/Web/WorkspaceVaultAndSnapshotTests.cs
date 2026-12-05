using Microsoft.Data.Sqlite;
using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Web;

public sealed class WorkspaceVaultAndSnapshotTests
{
    private const string ValidPassphrase = "Synthetic-Web-Vault-Passphrase-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task VaultLifecycle_SeedsSyntheticUat_BuildsFullSnapshot_AndRestoresEncryptedBackup()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), "ComptaOPN-WebVault-Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rootDir);
        var dbPath = Path.Combine(rootDir, "office.db");
        var backupDir = Path.Combine(rootDir, "backups");

        try
        {
            using var vault = new WorkspaceVaultManager(dbPath, backupDir);
            Assert.False(vault.GetAuthStatus().DatabaseExists);
            Assert.False(vault.GetAuthStatus().IsUnlocked);

            // Reject short passphrase (< 12 chars)
            await Assert.ThrowsAsync<ArgumentException>(() =>
                vault.InitOrUnlockAsync("short", requireNewDatabase: true, CancellationToken));

            var (token, runtime) = await vault.InitOrUnlockAsync(ValidPassphrase, requireNewDatabase: true, CancellationToken);
            Assert.Equal(64, token.Length);
            Assert.True(vault.ValidateSessionToken(token));
            Assert.False(vault.ValidateSessionToken("forged-token"));

            await SyntheticUatSeedService.SeedAsync(runtime, CancellationToken);
            var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, CancellationToken);

            Assert.Equal(2, snapshot.Kpis.TotalFiles);
            Assert.Equal(2, snapshot.Accounts.Count);
            Assert.NotEmpty(snapshot.OpnLedgerEntries);
            Assert.NotEmpty(snapshot.SdcLedgerEntries);
            Assert.NotEmpty(snapshot.SdcSourceReceipts);
            Assert.NotEmpty(snapshot.SdcAllocationHolds);
            Assert.NotEmpty(snapshot.IncomingLoanCheques);
            Assert.Single(snapshot.OfficeDeposits);
            Assert.Single(snapshot.Statements);

            // Export encrypted SQLCipher backup, lock, verify wrong passphrase fails, then restore!
            var exported = await vault.ExportBackupAsync(CancellationToken);
            Assert.NotEmpty(exported.Base64Content);
            Assert.Equal(64, exported.Sha256.Length);

            await vault.LockAsync(CancellationToken);
            Assert.False(vault.ValidateSessionToken(token));

            await Assert.ThrowsAsync<SqliteException>(() =>
                vault.InitOrUnlockAsync("Wrong-Synthetic-Passphrase-9999", requireNewDatabase: false, CancellationToken));

            var (restoredToken, restoreInfo, restoredRuntime) = await vault.RestoreFromBase64Async(
                ValidPassphrase, exported.Base64Content, CancellationToken);
            Assert.True(vault.ValidateSessionToken(restoredToken));
            Assert.NotNull(restoreInfo.PreservedPreviousPath);

            var restoredSnapshot = await WorkspaceSnapshotBuilder.BuildAsync(restoredRuntime, CancellationToken);
            Assert.Equal(snapshot.Kpis.TotalFiles, restoredSnapshot.Kpis.TotalFiles);
            Assert.Equal(snapshot.SdcLedgerEntries.Count, restoredSnapshot.SdcLedgerEntries.Count);
        }
        finally
        {
            if (Directory.Exists(rootDir))
                Directory.Delete(rootDir, recursive: true);
        }
    }

    [Fact]
    public void WebInputParser_ParsesArabicAndAsciiDecimals_WithoutFloatingPointDrift()
    {
        Assert.Equal(125050L, WebInputParser.ParsePositiveMoney("1 250,50", "amount").Centimes);
        Assert.Equal(125050L, WebInputParser.ParsePositiveMoney("١٢٥٠٫٥٠", "amount").Centimes);
        Assert.Equal(125050L, WebInputParser.ParsePositiveMoney("\u2066\u200E1\u00A0250,50\u200E\u2069", "amount").Centimes);
        Assert.Equal(-35000L, WebInputParser.ParseSignedMoney("-350.00", "opening").Centimes);
        Assert.Equal(-350000L, WebInputParser.ParseSignedMoney("\u2066\u22123\u00A0500,00\u2069", "opening").Centimes);
        Assert.Equal(0L, WebInputParser.ParseNonNegativeMoney("0", "tax").Centimes);
        Assert.Throws<ArgumentException>(() => WebInputParser.ParsePositiveMoney("0", "amount"));
        Assert.Throws<ArgumentException>(() => WebInputParser.ParsePositiveMoney("1,250.50", "amount"));
    }
}
