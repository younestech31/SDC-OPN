using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Web;

/// <summary>Deterministic serialization of lifecycle response work and competing lifecycle requests.</summary>
public sealed class LifecycleResponseGateTests
{
    private const string Key = "SYN-lifecycle-gate-original-key-2026";
    private const string NewKey = "SYN-lifecycle-gate-rekeyed-key-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("init", false)]
    [InlineData("init", true)]
    [InlineData("unlock", false)]
    [InlineData("unlock", true)]
    [InlineData("restore", false)]
    [InlineData("restore", true)]
    public async Task ResponseWork_CompletesBeforeLockOrReplacement(string operation, bool replace)
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-lifecycle-gate-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var entered = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            using var vault = new WorkspaceVaultManager(Path.Combine(root, "office.db"), Path.Combine(root, "backups"));
            string? backup = null;
            if (operation != "init")
            {
                await vault.InitOrUnlockAsync(Key, true, Ct);
                backup = (await vault.ExportBackupAsync(Ct)).Base64Content;
            }

            async Task<string> BuildResponse(string token, UnlockedWorkspaceRuntime runtime, CancellationToken ct)
            {
                entered.SetResult(token);
                await release.Task.WaitAsync(ct);
                await AuditLogRecorder.TryAppendAsync(runtime, "SYN.response", cancellationToken: ct);
                var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, ct);
                Assert.Equal(2, snapshot.Accounts.Count);
                return token;
            }

            var response = operation == "restore"
                ? vault.RestoreWithResponseAsync(Key, backup!, (token, _, runtime, ct) => BuildResponse(token, runtime, ct), Ct)
                : vault.InitOrUnlockWithResponseAsync(Key, operation == "init", BuildResponse, Ct);
            var token = await entered.Task.WaitAsync(Ct);
            Task competitor = replace
                ? vault.InitOrUnlockAsync(Key, false, Ct)
                : vault.LockWithSessionAsync(token, Ct);
            Assert.False(competitor.IsCompleted);
            release.SetResult();
            Assert.Equal(token, await response);
            await competitor;
            Assert.False(await vault.ValidateSessionTokenAsync(token, Ct));
        }
        finally
        {
            release.TrySetResult();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task RekeyAudit_CompletesOnOriginalDatabaseBeforeRestore()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-lifecycle-rekey-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            using var vault = new WorkspaceVaultManager(Path.Combine(root, "office.db"), Path.Combine(root, "backups"));
            await vault.InitOrUnlockAsync(Key, true, Ct);
            var backup = await vault.ExportBackupAsync(Ct);
            var rekey = vault.RekeyWithActiveSessionAsync(Key, NewKey, async (runtime, ct) =>
            {
                entered.SetResult();
                await release.Task.WaitAsync(ct);
                await AuditLogRecorder.TryAppendAsync(runtime, "auth.rekey", cancellationToken: ct);
            }, Ct);
            await entered.Task.WaitAsync(Ct);
            var restore = vault.RestoreFromBase64Async(Key, backup.Base64Content, Ct);
            Assert.False(restore.IsCompleted);
            release.SetResult();
            await rekey;
            var (_, info, restored) = await restore;
            Assert.DoesNotContain(await restored.AuditLog.ListAsync(20, Ct), entry => entry.Action == "auth.rekey");
            Assert.NotNull(info.PreservedPreviousPath);
            var archivedPath = Path.Combine(root, info.PreservedPreviousPath!);
            // Restore reports the preserved file name; open it under the key it had at replacement.
            using var archivedVault = new WorkspaceVaultManager(archivedPath, Path.Combine(root, "archive-backups"));
            var (_, archived) = await archivedVault.InitOrUnlockAsync(NewKey, false, Ct);
            Assert.Contains(await archived.AuditLog.ListAsync(20, Ct), entry => entry.Action == "auth.rekey");
        }
        finally
        {
            release.TrySetResult();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task LockedRekey_DoesNotRunActiveSessionCallback()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-lifecycle-locked-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            using var vault = new WorkspaceVaultManager(Path.Combine(root, "office.db"), Path.Combine(root, "backups"));
            await vault.InitOrUnlockAsync(Key, true, Ct);
            await vault.LockAsync(Ct);
            var called = false;
            await vault.RekeyWithActiveSessionAsync(Key, NewKey, (_, _) => { called = true; return Task.CompletedTask; }, Ct);
            Assert.False(called);
            Assert.False(vault.GetAuthStatus().IsUnlocked);
            var (token, _) = await vault.InitOrUnlockAsync(NewKey, false, Ct);
            Assert.True(await vault.ValidateSessionTokenAsync(token, Ct));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task CancelledRestoreResponse_DoesNotRollBackRestore_AndGateIsReusable()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-lifecycle-restore-cancel-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            using var vault = new WorkspaceVaultManager(Path.Combine(root, "office.db"), Path.Combine(root, "backups"));
            var (first, _) = await vault.InitOrUnlockAsync(Key, true, Ct);
            var backup = await vault.ExportBackupAsync(Ct);
            using var cancel = new CancellationTokenSource();
            var entered = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var restore = vault.RestoreWithResponseAsync(Key, backup.Base64Content, async (token, _, _, ct) =>
            {
                entered.SetResult(token);
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return true;
            }, cancel.Token);
            var restoredToken = await entered.Task.WaitAsync(Ct);
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => restore);
            Assert.False(await vault.ValidateSessionTokenAsync(first, Ct));
            Assert.True(await vault.ValidateSessionTokenAsync(restoredToken, Ct));
            Assert.NotEmpty(Directory.GetFiles(root, "office.db.pre-restore-*.db"));
            Assert.True(await vault.ExecuteWithSessionAsync(restoredToken, (_, _) => Task.FromResult(true), Ct));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task CancelledRekeyAudit_DoesNotUndoRekey_AndGateIsReusable()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-lifecycle-rekey-cancel-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            using var vault = new WorkspaceVaultManager(Path.Combine(root, "office.db"), Path.Combine(root, "backups"));
            var (token, _) = await vault.InitOrUnlockAsync(Key, true, Ct);
            using var cancel = new CancellationTokenSource();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var rekey = vault.RekeyWithActiveSessionAsync(Key, NewKey, async (_, ct) =>
            {
                entered.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            }, cancel.Token);
            await entered.Task.WaitAsync(Ct);
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rekey);
            Assert.True(await vault.ValidateSessionTokenAsync(token, Ct));
            await vault.LockAsync(Ct);
            var (next, _) = await vault.InitOrUnlockAsync(NewKey, false, Ct);
            Assert.True(await vault.ValidateSessionTokenAsync(next, Ct));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task CancelledResponseCallback_ReleasesGateWithoutUndoingInitialization()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-lifecycle-cancel-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            using var vault = new WorkspaceVaultManager(Path.Combine(root, "office.db"), Path.Combine(root, "backups"));
            using var cancel = new CancellationTokenSource();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var opening = vault.InitOrUnlockWithResponseAsync(Key, true, async (_, _, ct) =>
            {
                entered.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return true;
            }, cancel.Token);
            await entered.Task.WaitAsync(Ct);
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
            Assert.True(vault.GetAuthStatus().DatabaseExists);
            var (token, _) = await vault.InitOrUnlockAsync(Key, false, Ct);
            Assert.True(await vault.ValidateSessionTokenAsync(token, Ct));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
