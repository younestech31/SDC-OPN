using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Domain.Treasury;

/// <summary>
/// A line copied from a treasury statement. Matching is always explicit and
/// one-to-one; this entity never creates or adjusts a ledger movement.
/// </summary>
public sealed class TreasuryStatementLine
{
    private TreasuryStatementLine(
        Guid id,
        Guid statementId,
        Guid treasuryAccountId,
        LedgerDirection direction,
        Money amount,
        DateOnly occurredOn,
        string? reference,
        string? description,
        Guid? matchedLedgerEntryId)
    {
        Id = id;
        StatementId = statementId;
        TreasuryAccountId = treasuryAccountId;
        Direction = direction;
        Amount = amount;
        OccurredOn = occurredOn;
        Reference = reference;
        Description = description;
        MatchedLedgerEntryId = matchedLedgerEntryId;
    }

    public Guid Id { get; }
    public Guid StatementId { get; }
    public Guid TreasuryAccountId { get; }
    public LedgerDirection Direction { get; }
    public Money Amount { get; }
    public DateOnly OccurredOn { get; }
    public string? Reference { get; }
    public string? Description { get; }
    public Guid? MatchedLedgerEntryId { get; private set; }

    public static TreasuryStatementLine Create(
        TreasuryStatement statement,
        LedgerDirection direction,
        Money amount,
        DateOnly occurredOn,
        string? reference,
        string? description)
    {
        ArgumentNullException.ThrowIfNull(statement);
        if (!Enum.IsDefined(direction))
            throw new ArgumentOutOfRangeException(nameof(direction));
        if (amount <= Money.Zero)
            throw new ArgumentOutOfRangeException(nameof(amount), "The amount must be greater than zero.");
        if (occurredOn < statement.PeriodStart || occurredOn > statement.PeriodEnd)
            throw new ArgumentOutOfRangeException(nameof(occurredOn), "The statement line must fall within its statement period.");

        return new TreasuryStatementLine(
            Guid.NewGuid(),
            statement.Id,
            statement.TreasuryAccountId,
            direction,
            amount,
            occurredOn,
            NormalizeOptional(reference, nameof(reference), 120),
            NormalizeOptional(description, nameof(description), 300),
            null);
    }

    public static TreasuryStatementLine Rehydrate(
        Guid id,
        Guid statementId,
        Guid treasuryAccountId,
        LedgerDirection direction,
        Money amount,
        DateOnly occurredOn,
        string? reference,
        string? description,
        Guid? matchedLedgerEntryId)
    {
        if (id == Guid.Empty || statementId == Guid.Empty || treasuryAccountId == Guid.Empty)
            throw new ArgumentException("Valid statement, account, and line identifiers are required.");
        if (!Enum.IsDefined(direction))
            throw new ArgumentOutOfRangeException(nameof(direction));
        if (amount <= Money.Zero)
            throw new ArgumentOutOfRangeException(nameof(amount));
        return new TreasuryStatementLine(
            id, statementId, treasuryAccountId, direction, amount, occurredOn,
            NormalizeOptional(reference, nameof(reference), 120),
            NormalizeOptional(description, nameof(description), 300),
            matchedLedgerEntryId);
    }

    public void Match(LedgerEntry ledgerEntry)
    {
        ArgumentNullException.ThrowIfNull(ledgerEntry);
        if (MatchedLedgerEntryId is not null)
            throw new InvalidOperationException("This statement line is already matched.");
        if (ledgerEntry.TreasuryAccountId != TreasuryAccountId)
            throw new InvalidOperationException("A statement line can only match a ledger entry from the same treasury account.");
        if (ledgerEntry.Status != LedgerEntryStatus.Posted)
            throw new InvalidOperationException("Only posted ledger entries can be reconciled.");
        if (ledgerEntry.Direction != Direction || ledgerEntry.Amount != Amount)
            throw new InvalidOperationException("Statement and ledger direction and amount must match exactly.");

        MatchedLedgerEntryId = ledgerEntry.Id;
    }

    private static string? NormalizeOptional(string? value, string parameterName, int maxLength)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrEmpty(normalized))
            return null;
        if (normalized.Length > maxLength)
            throw new ArgumentOutOfRangeException(parameterName, $"Maximum length is {maxLength} characters.");
        if (normalized.Any(char.IsControl))
            throw new ArgumentException("Control characters are not allowed.", parameterName);
        return normalized;
    }
}
