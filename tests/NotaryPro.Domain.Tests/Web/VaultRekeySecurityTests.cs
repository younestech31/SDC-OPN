using Microsoft.Data.Sqlite;
using NotaryPro.Application.Abstractions;
using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Web;

public sealed class VaultRekeySecurityTests
{
    private const string Original = "SYN-original-passphrase-2026";
    private const string Wrong = "SYN-incorrect-passphrase-2026";
    private const string Replacement = "SYN-new'quoted-passphrase-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WrongCurrentPassphrase_DoesNotChangeKeyOrData_AndSessionBecomesLocked()
    {
        var root = CreateRoot();
        try
        {
            using var vault = CreateVault(root);
            var (token, runtime) = await vault.InitOrUnlockAsync(Original, true, Ct);
            await SaveMarker(runtime);
            await Assert.ThrowsAsync<SqliteException>(() => vault.RekeyAsync(Wrong, Replacement, Ct));

            // Document the current fail-closed behaviour: a failed rekey closes the live runtime.
            Assert.False(vault.GetAuthStatus().IsUnlocked);
            Assert.False(vault.ValidateSessionToken(token));
            await Assert.ThrowsAsync<SqliteException>(() => vault.InitOrUnlockAsync(Replacement, false, Ct));
            var (_, reopened) = await vault.InitOrUnlockAsync(Original, false, Ct);
            Assert.Equal("SYN-REKEY-MARKER", (await reopened.OfficeProfiles.GetAsync(Ct))?.OfficeName);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task LockedRekey_HandlesQuotedPassphrase_AndPreservesData()
    {
        var root = CreateRoot();
        try
        {
            using var vault = CreateVault(root);
            var (token, runtime) = await vault.InitOrUnlockAsync(Original, true, Ct);
            await SaveMarker(runtime);
            await vault.LockAsync(Ct);
            await vault.RekeyAsync(Original, Replacement, Ct);
            Assert.False(vault.GetAuthStatus().IsUnlocked);
            Assert.False(vault.ValidateSessionToken(token));
            await Assert.ThrowsAsync<SqliteException>(() => vault.InitOrUnlockAsync(Original, false, Ct));
            var (newToken, reopened) = await vault.InitOrUnlockAsync(Replacement, false, Ct);
            Assert.True(vault.ValidateSessionToken(newToken));
            Assert.Equal("SYN-REKEY-MARKER", (await reopened.OfficeProfiles.GetAsync(Ct))?.OfficeName);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static async Task SaveMarker(UnlockedWorkspaceRuntime runtime) =>
        await runtime.OfficeProfiles.UpsertAsync(
            new OfficeProfileData("SYN-REKEY-MARKER", "SYN-NAME", "SYN-ADDRESS", "SYN-REGION", "SYN-ID"),
            runtime.Clock.UtcNow.ToUnixTimeMilliseconds(), Ct);

    private static string CreateRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-rekey-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    private static WorkspaceVaultManager CreateVault(string root) =>
        new(Path.Combine(root, "office.db"), Path.Combine(root, "backups"));
}
