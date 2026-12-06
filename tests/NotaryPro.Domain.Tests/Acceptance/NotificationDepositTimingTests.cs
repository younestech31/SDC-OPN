using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;
using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Acceptance;

public sealed class NotificationDepositTimingTests
{
    [Fact]
    public async Task ReadyNotification_CountsDaysSinceVerificationNotDeposit()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-notification-timing-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            using var vault = new WorkspaceVaultManager(Path.Combine(root, "office.db"), Path.Combine(root, "backups"));
            var (_, runtime) = await vault.InitOrUnlockAsync("SYN-notification-timing-passphrase", true, TestContext.Current.CancellationToken);
            var ct = TestContext.Current.CancellationToken;
            var now = runtime.Clock.UtcNow;
            var today = DateOnly.FromDateTime(now.UtcDateTime);
            var party = Party.Create("SYN-Depositor", PartyType.Individual, null, now);
            var taxOffice = Party.Create("SYN-Tax-Office", PartyType.Organization, null, now);
            await runtime.ClientSubledgerRepository.AddPartyAsync(party, ct);
            await runtime.ClientSubledgerRepository.AddPartyAsync(taxOffice, ct);
            var file = OfficeFile.Create("SYN-NOTIF-FILE", "SYN-Notification file", today.AddDays(-10), now);
            await new SqliteOfficeFileRepository(runtime.Database).AddAsync(file, ct);
            var deposit = await runtime.OfficeDeposits.RegisterDepositAsync(
                TreasuryAccountCode.OPN, file.Id, party.Id, party.Id, null,
                Money.FromDinars(1000m), today.AddDays(-10), "SYN-NOTIF-DEPOSIT", null, ct);
            var verification = await runtime.TaxVerifications.RegisterAsync(
                deposit.Id, "SYN-NOTIF-TAX", today, taxOffice.Id, Money.Zero, null, ct);

            var zeroDays = await NotificationEngine.ComputeActiveAsync(
                runtime with { Clock = new FixedClock(verification.VerifiedAtUtc) }, ct);
            Assert.DoesNotContain(zeroDays, item => item.Kind == "deposit.ready");
            Assert.Contains(zeroDays, item => item.Kind == "deposit.unsettled");

            var twoDays = await NotificationEngine.ComputeActiveAsync(
                runtime with { Clock = new FixedClock(verification.VerifiedAtUtc.AddDays(2)) }, ct);
            Assert.DoesNotContain(twoDays, item => item.Kind == "deposit.ready");

            var threeDays = await NotificationEngine.ComputeActiveAsync(
                runtime with { Clock = new FixedClock(verification.VerifiedAtUtc.AddDays(3)) }, ct);
            var ready = Assert.Single(threeDays, item => item.Kind == "deposit.ready");
            Assert.Contains("منذ 3 يوماً", ready.Body, StringComparison.Ordinal);
            Assert.DoesNotContain(threeDays, item => item.Kind == "deposit.unsettled" && item.EntityId == deposit.Id.ToString("D"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }
}
