using NotaryPro.Application.Abstractions;
using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Web;

/// <summary>
/// SEC-02: session token properties — 256-bit entropy, uniqueness per unlock,
/// invalidation on lock, and rejection of forged tokens of the same shape.
/// </summary>
public sealed class SessionSecurityTests
{
    private const string Passphrase = "Synthetic-Session-Security-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SessionTokens_AreHex256Bit_UniquePerUnlock_AndDieOnLock()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), "ComptaOPN-SessionTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rootDir);
        try
        {
            using var vault = new WorkspaceVaultManager(
                Path.Combine(rootDir, "office.db"),
                Path.Combine(rootDir, "backups"));

            var (firstToken, _) = await vault.InitOrUnlockAsync(Passphrase, requireNewDatabase: true, CancellationToken);

            // 32 random bytes rendered as lowercase hex → 64 characters.
            Assert.Equal(64, firstToken.Length);
            Assert.Matches("^[0-9a-f]{64}$", firstToken);
            Assert.True(vault.ValidateSessionToken(firstToken));

            // A forged token of the exact same shape must still fail.
            var forged = new string('a', 64);
            Assert.False(vault.ValidateSessionToken(forged));
            Assert.False(vault.ValidateSessionToken(firstToken + "0"));
            Assert.False(vault.ValidateSessionToken(firstToken[..63]));

            await vault.LockAsync(CancellationToken);
            Assert.False(vault.ValidateSessionToken(firstToken));

            // A fresh unlock issues a different token — old sessions never revive.
            var (secondToken, _) = await vault.InitOrUnlockAsync(Passphrase, requireNewDatabase: false, CancellationToken);
            Assert.NotEqual(firstToken, secondToken);
            Assert.True(vault.ValidateSessionToken(secondToken));
            Assert.False(vault.ValidateSessionToken(firstToken));
        }
        finally
        {
            if (Directory.Exists(rootDir))
                Directory.Delete(rootDir, recursive: true);
        }
    }

    [Fact]
    public async Task ShortOrControlCharacterPassphrases_AreRejectedBeforeAnyTokenIssued()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), "ComptaOPN-SessionTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rootDir);
        try
        {
            using var vault = new WorkspaceVaultManager(
                Path.Combine(rootDir, "office.db"),
                Path.Combine(rootDir, "backups"));

            await Assert.ThrowsAsync<ArgumentException>(() =>
                vault.InitOrUnlockAsync("short", requireNewDatabase: true, CancellationToken));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                vault.InitOrUnlockAsync("has\u0007control-char", requireNewDatabase: true, CancellationToken));

            Assert.False(vault.GetAuthStatus().IsUnlocked);
            Assert.False(vault.ValidateSessionToken(new string('0', 64)));
        }
        finally
        {
            if (Directory.Exists(rootDir))
                Directory.Delete(rootDir, recursive: true);
        }
    }
    [Fact]
    public async Task AuthenticatedLock_RejectsExpiredAndStaleTokens_AndAuditsSuccessfulLock()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), "ComptaOPN-SessionTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rootDir);
        try
        {
            var clock = new AdjustableClock { UtcNow = new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero) };
            using var vault = new WorkspaceVaultManager(
                Path.Combine(rootDir, "office.db"), Path.Combine(rootDir, "backups"), clock);
            var (firstToken, runtime) = await vault.InitOrUnlockAsync(Passphrase, true, CancellationToken);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                vault.LockWithSessionAsync(new string('a', 64), CancellationToken));
            Assert.True(vault.ValidateSessionToken(firstToken));
            Assert.DoesNotContain(await runtime.AuditLog.ListAsync(20, CancellationToken), item => item.Action == "auth.lock");

            clock.UtcNow = clock.UtcNow.AddHours(8);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => vault.LockWithSessionAsync(firstToken, CancellationToken));
            var (secondToken, _) = await vault.InitOrUnlockAsync(Passphrase, false, CancellationToken);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => vault.LockWithSessionAsync(firstToken, CancellationToken));
            Assert.True(vault.ValidateSessionToken(secondToken));
            await vault.LockWithSessionAsync(secondToken, CancellationToken);
            Assert.False(vault.ValidateSessionToken(secondToken));

            var (_, reopened) = await vault.InitOrUnlockAsync(Passphrase, false, CancellationToken);
            var locks = (await reopened.AuditLog.ListAsync(20, CancellationToken)).Where(item => item.Action == "auth.lock").ToArray();
            var entry = Assert.Single(locks);
            Assert.Equal("Success", entry.Outcome);
        }
        finally { Directory.Delete(rootDir, recursive: true); }
    }

    [Fact]
    public async Task QueuedOldLock_CannotCloseReplacementSession()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), "ComptaOPN-SessionTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rootDir);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            using var vault = new WorkspaceVaultManager(
                Path.Combine(rootDir, "office.db"), Path.Combine(rootDir, "backups"));
            var (firstToken, _) = await vault.InitOrUnlockAsync(Passphrase, true, CancellationToken);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var blocker = vault.ExecuteWithRuntimeAsync(async (_, token) =>
            {
                entered.SetResult();
                await release.Task.WaitAsync(token);
                return true;
            }, CancellationToken);
            await entered.Task.WaitAsync(CancellationToken);
            // Both calls wait behind the existing operation. If the old lock
            // wins first it may close the old session; if the replacement wins,
            // the old lock must fail. In either case the new session must survive.
            var replacement = vault.InitOrUnlockAsync(Passphrase, false, CancellationToken);
            var staleLock = vault.LockWithSessionAsync(firstToken, CancellationToken);
            release.SetResult();
            await blocker;
            var (secondToken, _) = await replacement;
            try { await staleLock; } catch (UnauthorizedAccessException) { }
            Assert.NotEqual(firstToken, secondToken);
            Assert.True(vault.ValidateSessionToken(secondToken));
        }
        finally
        {
            release.TrySetResult();
            if (Directory.Exists(rootDir)) Directory.Delete(rootDir, recursive: true);
        }
    }

    private sealed class AdjustableClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; }
    }

}
