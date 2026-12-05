using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Domain.Treasury;

/// <summary>
/// A manually recorded bank/treasury statement period for exactly one account.
/// It stores the balances declared by the statement; it never changes ledger entries.
/// </summary>
public sealed class TreasuryStatement
{
    private TreasuryStatement(
        Guid id,
        Guid treasuryAccountId,
        string reference,
        DateOnly periodStart,
        DateOnly periodEnd,
        Money openingBalance,
        Money closingBalance,
        DateTimeOffset recordedAtUtc)
    {
        Id = id;
        TreasuryAccountId = treasuryAccountId;
        Reference = reference;
        PeriodStart = periodStart;
        PeriodEnd = periodEnd;
        OpeningBalance = openingBalance;
        ClosingBalance = closingBalance;
        RecordedAtUtc = recordedAtUtc;
    }

    public Guid Id { get; }
    public Guid TreasuryAccountId { get; }
    public string Reference { get; }
    public DateOnly PeriodStart { get; }
    public DateOnly PeriodEnd { get; }
    public Money OpeningBalance { get; }
    public Money ClosingBalance { get; }
    public DateTimeOffset RecordedAtUtc { get; }

    public static TreasuryStatement Create(
        Guid treasuryAccountId,
        string reference,
        DateOnly periodStart,
        DateOnly periodEnd,
        Money openingBalance,
        Money closingBalance,
        DateTimeOffset recordedAtUtc)
    {
        if (treasuryAccountId == Guid.Empty)
            throw new ArgumentException("A treasury account is required.", nameof(treasuryAccountId));
        var normalizedReference = reference?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedReference) || normalizedReference.Length > 120)
            throw new ArgumentException("A statement reference is required (maximum 120 characters).", nameof(reference));
        if (normalizedReference.Any(char.IsControl))
            throw new ArgumentException("Control characters are not allowed.", nameof(reference));
        if (periodStart == DateOnly.MinValue || periodEnd < periodStart)
            throw new ArgumentException("A valid statement period is required.");
        if (recordedAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("A valid recording timestamp is required.", nameof(recordedAtUtc));

        return new TreasuryStatement(
            Guid.NewGuid(),
            treasuryAccountId,
            normalizedReference,
            periodStart,
            periodEnd,
            openingBalance,
            closingBalance,
            recordedAtUtc.ToUniversalTime());
    }

    public static TreasuryStatement Rehydrate(
        Guid id,
        Guid treasuryAccountId,
        string reference,
        DateOnly periodStart,
        DateOnly periodEnd,
        Money openingBalance,
        Money closingBalance,
        DateTimeOffset recordedAtUtc)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("A valid statement identifier is required.", nameof(id));
        var statement = Create(
            treasuryAccountId, reference, periodStart, periodEnd,
            openingBalance, closingBalance, recordedAtUtc);
        return new TreasuryStatement(
            id, statement.TreasuryAccountId, statement.Reference,
            statement.PeriodStart, statement.PeriodEnd,
            statement.OpeningBalance, statement.ClosingBalance,
            statement.RecordedAtUtc);
    }
}
