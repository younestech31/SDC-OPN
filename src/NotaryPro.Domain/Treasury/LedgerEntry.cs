using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Domain.Treasury;

/// <summary>
/// A single receipt or disbursement in exactly one treasury account.
/// Registration remains pending until documentary evidence is recorded.
/// Only posted entries contribute to the account balance.
/// </summary>
public sealed class LedgerEntry
{
    private LedgerEntry(
        Guid id,
        Guid treasuryAccountId,
        LedgerDirection direction,
        Money amount,
        DateOnly occurredOn,
        DateTimeOffset recordedAtUtc,
        string? reference,
        string? notes,
        PaymentMethod? paymentMethod)
    {
        Id = id;
        TreasuryAccountId = treasuryAccountId;
        Direction = direction;
        Amount = amount;
        OccurredOn = occurredOn;
        RecordedAtUtc = recordedAtUtc;
        Reference = reference;
        Notes = notes;
        PaymentMethod = paymentMethod;
        Status = LedgerEntryStatus.PendingEvidence;
    }

    public Guid Id { get; }
    public Guid TreasuryAccountId { get; }
    public LedgerDirection Direction { get; }
    public Money Amount { get; }
    public DateOnly OccurredOn { get; }
    public DateTimeOffset RecordedAtUtc { get; }
    public string? Reference { get; }
    public string? Notes { get; }
    /// <summary>Optional payment method metadata (cash / transfer / cheque ...).</summary>
    public PaymentMethod? PaymentMethod { get; }
    public LedgerEntryStatus Status { get; private set; }
    public string? EvidenceReference { get; private set; }
    public DateTimeOffset? PostedAtUtc { get; private set; }

    public static LedgerEntry CreatePending(
        Guid treasuryAccountId,
        LedgerDirection direction,
        Money amount,
        DateOnly occurredOn,
        string? reference,
        string? notes,
        DateTimeOffset recordedAtUtc,
        PaymentMethod? paymentMethod = null)
    {
        if (treasuryAccountId == Guid.Empty)
            throw new ArgumentException("A treasury account is required.", nameof(treasuryAccountId));
        if (!Enum.IsDefined(direction))
            throw new ArgumentOutOfRangeException(nameof(direction));
        if (amount <= Money.Zero)
            throw new ArgumentOutOfRangeException(nameof(amount), "The amount must be greater than zero.");
        if (occurredOn == DateOnly.MinValue)
            throw new ArgumentException("A valid movement date is required.", nameof(occurredOn));
        if (recordedAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("A valid recording timestamp is required.", nameof(recordedAtUtc));
        if (paymentMethod is PaymentMethod definedMethod && !Enum.IsDefined(definedMethod))
            throw new ArgumentOutOfRangeException(nameof(paymentMethod));

        return new LedgerEntry(
            Guid.NewGuid(),
            treasuryAccountId,
            direction,
            amount,
            occurredOn,
            recordedAtUtc.ToUniversalTime(),
            NormalizeOptional(reference, nameof(reference), 120),
            NormalizeOptional(notes, nameof(notes), 500),
            paymentMethod);
    }

    public static LedgerEntry Rehydrate(
        Guid id,
        Guid treasuryAccountId,
        LedgerDirection direction,
        Money amount,
        DateOnly occurredOn,
        DateTimeOffset recordedAtUtc,
        string? reference,
        string? notes,
        LedgerEntryStatus status,
        string? evidenceReference,
        DateTimeOffset? postedAtUtc,
        PaymentMethod? paymentMethod = null)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("A valid ledger entry identifier is required.", nameof(id));
        if (!Enum.IsDefined(status))
            throw new ArgumentOutOfRangeException(nameof(status));

        var entry = CreatePending(
            treasuryAccountId, direction, amount, occurredOn, reference, notes, recordedAtUtc, paymentMethod);

        var restored = new LedgerEntry(
            id,
            entry.TreasuryAccountId,
            entry.Direction,
            entry.Amount,
            entry.OccurredOn,
            entry.RecordedAtUtc,
            entry.Reference,
            entry.Notes,
            entry.PaymentMethod);

        if (status == LedgerEntryStatus.PendingEvidence)
        {
            if (!string.IsNullOrWhiteSpace(evidenceReference) || postedAtUtc is not null)
                throw new ArgumentException("A pending entry cannot contain posting evidence.");
            return restored;
        }

        restored.Post(
            evidenceReference ?? string.Empty,
            postedAtUtc ?? DateTimeOffset.MinValue);
        return restored;
    }

    public void Post(string evidenceReference, DateTimeOffset postedAtUtc)
    {
        if (Status != LedgerEntryStatus.PendingEvidence)
            throw new InvalidOperationException("Only an entry awaiting evidence can be posted.");
        if (postedAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("A valid posting timestamp is required.", nameof(postedAtUtc));

        EvidenceReference = NormalizeRequired(evidenceReference, nameof(evidenceReference), 160);
        PostedAtUtc = postedAtUtc.ToUniversalTime();
        Status = LedgerEntryStatus.Posted;
    }

    private static string NormalizeRequired(string? value, string parameterName, int maxLength)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrWhiteSpace(normalized))
            throw new ArgumentException("A value is required.", parameterName);
        if (normalized.Length > maxLength)
            throw new ArgumentOutOfRangeException(parameterName, $"Maximum length is {maxLength} characters.");
        if (normalized.Any(char.IsControl))
            throw new ArgumentException("Control characters are not allowed.", parameterName);
        return normalized;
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
