using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Web;

/// <summary>Controlled interleavings of the original lifecycle endpoint patterns.</summary>
public sealed class LifecycleRaceReproducerTests
{
    private const string Key = "SYN-lifecycle-race-original-key-2026";
    private const string NewKey = "SYN-lifecycle-race-rekeyed-key-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task UnguardedLifecycleRuntime_IsDisposedBeforeResponseWork(bool restore, bool replace)
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-lifecycle-race-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            using var vault = new WorkspaceVaultManager(Path.Combine(root, "office.db"), Path.Combine(root, "backups"));
            await vault.InitOrUnlockAsync(Key, true, Ct);
            var backup = await vault.ExportBackupAsync(Ct);
            var (issuedToken, runtime) = restore
                ? Unpack(await vault.RestoreFromBase64Async(Key, backup.Base64Content, Ct))
                : await vault.InitOrUnlockAsync(Key, false, Ct);

            // The original HTTP handlers use runtime after the lifecycle method
            // returns. Force a lock/replacement in precisely that gap.
            if (replace)
                await vault.InitOrUnlockAsync(Key, false, Ct);
            else
                await vault.LockWithSessionAsync(issuedToken, Ct);

            Assert.False(await vault.ValidateSessionTokenAsync(issuedToken, Ct));
            await Assert.ThrowsAsync<ObjectDisposedException>(() => WorkspaceSnapshotBuilder.BuildAsync(runtime, Ct));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task UnguardedRekeyAudit_CanBeAppendedToAReplacementDatabase()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-lifecycle-audit-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            using var vault = new WorkspaceVaultManager(Path.Combine(root, "office.db"), Path.Combine(root, "backups"));
            await vault.InitOrUnlockAsync(Key, true, Ct);
            var backup = await vault.ExportBackupAsync(Ct);
            await vault.RekeyAsync(Key, NewKey, Ct);
            Assert.True(vault.GetAuthStatus().IsUnlocked); // original endpoint's check

            // Restore the earlier snapshot after the check, before its unbound audit.
            var (_, _, replacement) = await vault.RestoreFromBase64Async(Key, backup.Base64Content, Ct);
            await vault.ExecuteWithRuntimeAsync(async (runtime, ct) =>
            {
                await AuditLogRecorder.TryAppendAsync(runtime, "auth.rekey", cancellationToken: ct);
                return true;
            }, Ct);
            Assert.Contains(await replacement.AuditLog.ListAsync(20, Ct), entry => entry.Action == "auth.rekey");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static (string Token, UnlockedWorkspaceRuntime Runtime) Unpack(
        (string Token, NotaryPro.Web.Contracts.BackupRestoreInfoDto RestoreInfo, UnlockedWorkspaceRuntime Runtime) result) =>
        (result.Token, result.Runtime);
}
