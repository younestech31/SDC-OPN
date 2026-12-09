using NotaryPro.Application.Abstractions;
using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Web;

/// <summary>
/// SEC-02 / YOU-104: session expiry policy. The endpoint filter's exact
/// predicate (<c>SessionBoundWorkspace.ValidateSessionTokenAsync</c>) must
/// reject an idle-expired session, active use must slide the deadline, and a
/// passphrase unlock must replace the session while the old token stays dead.
/// </summary>
public sealed class SessionExpiryPolicyTests
{
    private const string Passphrase = "Synthetic-Session-Expiry-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ExpiredSession_FailsTheEndpointFilterPredicate_AndAuthStatusReportsIt()
    {
        var root = NewRoot();
        try
        {
            var clock = new AdjustableClock
            {
                UtcNow = new DateTimeOffset(2026, 12, 9, 9, 0, 0, TimeSpan.Zero),
            };
            using var vault = new WorkspaceVaultManager(
                Path.Combine(root, "office.db"), Path.Combine(root, "backups"), clock);
            var (token, _) = await vault.InitOrUnlockAsync(Passphrase, true, Ct);
            var request = new SessionBoundWorkspace(vault, token);

            // While fresh, the filter passes and the session is reported unlocked.
            Assert.True(await request.ValidateSessionTokenAsync(Ct));
            Assert.True(vault.GetAuthStatus().IsUnlocked);

            // Exactly at the deadline the predicate turns false — this is the
            // same check the Kestrel endpoint filter runs before every request.
            clock.UtcNow = clock.UtcNow.AddHours(8);
            Assert.False(await request.ValidateSessionTokenAsync(Ct));
            Assert.False(vault.ValidateSessionToken(token));
            var status = vault.GetAuthStatus();
            Assert.True(status.DatabaseExists);
            Assert.False(status.IsUnlocked);
        }
        finally { DeleteRoot(root); }
    }

    [Fact]
    public async Task ActiveUse_SlidesTheDeadline_AndIdleUseDiesAtTheRenewedWindow()
    {
        var root = NewRoot();
        try
        {
            var clock = new AdjustableClock
            {
                UtcNow = new DateTimeOffset(2026, 12, 9, 9, 0, 0, TimeSpan.Zero),
            };
            using var vault = new WorkspaceVaultManager(
                Path.Combine(root, "office.db"), Path.Combine(root, "backups"), clock);
            var (token, _) = await vault.InitOrUnlockAsync(Passphrase, true, Ct);
            var request = new SessionBoundWorkspace(vault, token);

            // Use at +7h renews the deadline from +8h to +15h.
            clock.UtcNow = clock.UtcNow.AddHours(7);
            Assert.True(await request.ValidateSessionTokenAsync(Ct));

            // +14h is past the ORIGINAL deadline: only sliding renewal keeps
            // this alive; a fixed 8-hour window would already be dead here.
            clock.UtcNow = new DateTimeOffset(2026, 12, 9, 23, 0, 0, TimeSpan.Zero);
            Assert.True(await request.ValidateSessionTokenAsync(Ct));

            // The renewed window (+8h after the last validation) expires the
            // session exactly at its boundary, and it stays dead afterwards.
            clock.UtcNow = clock.UtcNow.AddHours(8);
            Assert.False(await request.ValidateSessionTokenAsync(Ct));
            clock.UtcNow = clock.UtcNow.AddHours(8);
            Assert.False(await request.ValidateSessionTokenAsync(Ct));
        }
        finally { DeleteRoot(root); }
    }

    [Fact]
    public async Task ExpiredSession_IsReplacedByAFreshUnlock_WhileTheOldTokenStaysDead()
    {
        var root = NewRoot();
        try
        {
            var clock = new AdjustableClock
            {
                UtcNow = new DateTimeOffset(2026, 12, 9, 9, 0, 0, TimeSpan.Zero),
            };
            using var vault = new WorkspaceVaultManager(
                Path.Combine(root, "office.db"), Path.Combine(root, "backups"), clock);
            var (expiredToken, _) = await vault.InitOrUnlockAsync(Passphrase, true, Ct);
            var expiredRequest = new SessionBoundWorkspace(vault, expiredToken);

            clock.UtcNow = clock.UtcNow.AddHours(8);
            Assert.False(await expiredRequest.ValidateSessionTokenAsync(Ct));

            // A passphrase unlock reissues the session without restarting the
            // database; the expired token never revives.
            var (freshToken, _) = await vault.InitOrUnlockAsync(Passphrase, false, Ct);
            Assert.NotEqual(expiredToken, freshToken);
            Assert.True(await new SessionBoundWorkspace(vault, freshToken).ValidateSessionTokenAsync(Ct));
            Assert.False(await expiredRequest.ValidateSessionTokenAsync(Ct));
            Assert.True(vault.GetAuthStatus().IsUnlocked);
        }
        finally { DeleteRoot(root); }
    }

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-session-expiry-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    private static void DeleteRoot(string root)
    {
        try
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup of temp artifacts.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class AdjustableClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; }
    }
}
