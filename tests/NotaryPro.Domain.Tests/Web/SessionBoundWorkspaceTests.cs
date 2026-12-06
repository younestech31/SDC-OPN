using NotaryPro.Application.Abstractions;
using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Web;

/// <summary>Deterministically models the gap between the API filter and gated work.</summary>
public sealed class SessionBoundWorkspaceTests
{
    private const string Passphrase = "SYN-bound-session-passphrase-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RevokedRequest_CannotRunOrExportAgainstReplacementSession(bool export)
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-bound-session-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            using var vault = new WorkspaceVaultManager(Path.Combine(root, "office.db"), Path.Combine(root, "backups"));
            var (first, _) = await vault.InitOrUnlockAsync(Passphrase, true, Ct);
            var request = new SessionBoundWorkspace(vault, first);
            Assert.True(await request.ValidateSessionTokenAsync(Ct)); // what the API filter checked

            // Deterministic interleaving: the request was authorized, then a
            // new unlock replaces the session before its gated work begins.
            var (second, _) = await vault.InitOrUnlockAsync(Passphrase, false, Ct);
            var callbackRan = false;
            await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
            {
                if (export)
                    await request.ExportBackupAsync(Ct);
                else
                    await request.ExecuteWithRuntimeAsync((_, _) => { callbackRan = true; return Task.FromResult(true); }, Ct);
            });
            Assert.False(callbackRan);
            Assert.Empty(Directory.GetFiles(Path.Combine(root, "backups")));
            Assert.True(vault.ValidateSessionToken(second));
            var current = new SessionBoundWorkspace(vault, second);
            Assert.True(await current.ExecuteWithRuntimeAsync((_, _) => Task.FromResult(true), Ct));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task SessionExpiringAfterInitialCheck_DoesNotRunGatedWork()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-bound-expired-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var clock = new AdjustableClock { UtcNow = new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero) };
            using var vault = new WorkspaceVaultManager(Path.Combine(root, "office.db"), Path.Combine(root, "backups"), clock);
            var (token, _) = await vault.InitOrUnlockAsync(Passphrase, true, Ct);
            var request = new SessionBoundWorkspace(vault, token);
            Assert.True(await request.ValidateSessionTokenAsync(Ct));
            clock.UtcNow = clock.UtcNow.AddHours(8);
            var callbackRan = false;
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                request.ExecuteWithRuntimeAsync((_, _) => { callbackRan = true; return Task.FromResult(true); }, Ct));
            Assert.False(callbackRan);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private sealed class AdjustableClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; }
    }
}
