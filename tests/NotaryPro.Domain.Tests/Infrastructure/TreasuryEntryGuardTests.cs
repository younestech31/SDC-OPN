using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class TreasuryEntryGuardTests
{
    private static readonly DateOnly OccurredOn = new(2026, 12, 10);
    private static readonly DateTimeOffset RecordedAt =
        new(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(TreasuryAccountCode.OPN)]
    [InlineData(TreasuryAccountCode.SDC)]
    public void DuplicateOperation_UsesTrimmedCaseInsensitiveReference(TreasuryAccountCode accountCode)
    {
        var existing = LedgerEntry.CreatePending(
            Guid.NewGuid(),
            LedgerDirection.Receipt,
            Money.FromDinars(125m),
            OccurredOn,
            "Reference-42",
            null,
            RecordedAt);

        var error = Assert.Throws<InvalidOperationException>(() =>
            TreasuryEntryGuard.EnsureNoDuplicateOperation(
                [existing],
                accountCode,
                LedgerDirection.Receipt,
                Money.FromDinars(125m),
                OccurredOn,
                "  reference-42  "));

        Assert.Contains(accountCode.ToString(), error.Message, StringComparison.Ordinal);
        Assert.Contains(existing.Id.ToString("D"), error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DuplicateOperation_TreatsNullAndWhitespaceReferencesAsEquivalent()
    {
        var existing = LedgerEntry.CreatePending(
            Guid.NewGuid(),
            LedgerDirection.Disbursement,
            Money.FromDinars(25m),
            OccurredOn,
            null,
            null,
            RecordedAt);

        Assert.Throws<InvalidOperationException>(() =>
            TreasuryEntryGuard.EnsureNoDuplicateOperation(
                [existing],
                TreasuryAccountCode.SDC,
                LedgerDirection.Disbursement,
                Money.FromDinars(25m),
                OccurredOn,
                "   "));
    }

    [Fact]
    public void DuplicateOperation_AllowsDifferentAccountScopeOrDifferentOperationFields()
    {
        var existing = LedgerEntry.CreatePending(
            Guid.NewGuid(),
            LedgerDirection.Receipt,
            Money.FromDinars(125m),
            OccurredOn,
            "SYN-REF",
            null,
            RecordedAt);

        TreasuryEntryGuard.EnsureNoDuplicateOperation(
            [existing],
            TreasuryAccountCode.OPN,
            LedgerDirection.Disbursement,
            Money.FromDinars(125m),
            OccurredOn,
            "SYN-REF");

        TreasuryEntryGuard.EnsureNoDuplicateOperation(
            [existing],
            TreasuryAccountCode.OPN,
            LedgerDirection.Receipt,
            Money.FromDinars(126m),
            OccurredOn,
            "SYN-REF");

        TreasuryEntryGuard.EnsureNoDuplicateOperation(
            [existing],
            TreasuryAccountCode.OPN,
            LedgerDirection.Receipt,
            Money.FromDinars(125m),
            OccurredOn.AddDays(1),
            "SYN-REF");

        TreasuryEntryGuard.EnsureNoDuplicateOperation(
            [existing],
            TreasuryAccountCode.OPN,
            LedgerDirection.Receipt,
            Money.FromDinars(125m),
            OccurredOn,
            "SYN-OTHER");
    }

    [Theory]
    [InlineData(TreasuryAccountCode.OPN)]
    [InlineData(TreasuryAccountCode.SDC)]
    public void DisbursementGuard_RejectsOnlyAmountsAbovePostedBalance(TreasuryAccountCode accountCode)
    {
        var balance = Money.FromDinars(100m);

        TreasuryEntryGuard.EnsureDisbursementCovered(
            accountCode, balance, Money.FromDinars(100m));

        TreasuryEntryGuard.EnsureDisbursementCovered(
            accountCode, balance, Money.FromDinars(99.99m));

        var error = Assert.Throws<InvalidOperationException>(() =>
            TreasuryEntryGuard.EnsureDisbursementCovered(
                accountCode, balance, Money.FromDinars(100.01m)));

        Assert.Contains(accountCode.ToString(), error.Message, StringComparison.Ordinal);
        Assert.Contains("ممنوع السالب", error.Message, StringComparison.Ordinal);
    }
}
