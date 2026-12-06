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
}
