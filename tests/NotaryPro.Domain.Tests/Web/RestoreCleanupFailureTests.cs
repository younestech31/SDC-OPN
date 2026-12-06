using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Web;

public sealed class RestoreCleanupFailureTests
{
    private const string Key = "SYN-restore-cleanup-failure-key-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CleanupFailureAfterInvalidUpload_ReleasesGate_AndPreservesExistingSession()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-restore-invalid-cleanup-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string? leakedUpload = null;
        try
        {
            using var vault = new WorkspaceVaultManager(
                Path.Combine(root, "office.db"), Path.Combine(root, "backups"), null,
                path => { leakedUpload = path; throw new IOException("SYN simulated deletion failure"); });
            var (token, _) = await vault.InitOrUnlockAsync(Key, true, Ct);
            var invalidBackup = Convert.ToBase64String(new byte[4096]);
            // Cleanup failure currently masks the original invalid-backup error.
            await Assert.ThrowsAsync<IOException>(() => vault.RestoreFromBase64Async(Key, invalidBackup, Ct));
            Assert.NotNull(leakedUpload);
            Assert.True(File.Exists(leakedUpload));
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            Assert.True(await vault.ValidateSessionTokenAsync(token, deadline.Token));
            Assert.True(await vault.ExecuteWithSessionAsync(token, (_, _) => Task.FromResult(true), deadline.Token));
            Assert.Empty(Directory.GetFiles(root, "office.db.pre-restore-*.db"));
        }
        finally
        {
            if (leakedUpload is not null && File.Exists(leakedUpload)) File.Delete(leakedUpload);
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task FailedTemporaryUploadDeletion_DoesNotLeaveLifecycleGateLocked()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-restore-cleanup-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string? leakedUpload = null;
        try
        {
            using var vault = new WorkspaceVaultManager(
                Path.Combine(root, "office.db"), Path.Combine(root, "backups"), null,
                path => { leakedUpload = path; throw new IOException("SYN simulated deletion failure"); });
            var (first, _) = await vault.InitOrUnlockAsync(Key, true, Ct);
            var backup = await vault.ExportBackupAsync(Ct);
            string? restoredToken = null;
            await Assert.ThrowsAsync<IOException>(() => vault.RestoreWithResponseAsync(Key, backup.Base64Content,
                (token, _, _, _) => { restoredToken = token; return Task.FromResult(true); }, Ct));
            Assert.NotNull(restoredToken);
            Assert.NotNull(leakedUpload);
            Assert.True(File.Exists(leakedUpload));
            Assert.NotEmpty(Directory.GetFiles(root, "office.db.pre-restore-*.db"));

            // A bounded cancellation is only a deadlock safeguard, not an
            // ordering mechanism: cleanup has already failed synchronously.
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            Assert.False(await vault.ValidateSessionTokenAsync(first, deadline.Token));
            Assert.True(await vault.ValidateSessionTokenAsync(restoredToken, deadline.Token));
        }
        finally
        {
            if (leakedUpload is not null && File.Exists(leakedUpload)) File.Delete(leakedUpload);
            Directory.Delete(root, recursive: true);
        }
    }
}
