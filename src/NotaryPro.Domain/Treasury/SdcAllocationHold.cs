using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Domain.Treasury;

/// <summary>
/// Immutable reservation of part of a posted SDC receipt while its final
/// beneficiary or file is being verified.
/// </summary>
public sealed class SdcAllocationHold
{
    private SdcAllocationHold(
        Guid id,
        Guid treasuryAccountId,
        Guid sourceLedgerEntryId,
        Money amount,
        string reason,
        DateTimeOffset createdAtUtc)
    {
        Id = id;
        TreasuryAccountId = treasuryAccountId;
        SourceLedgerEntryId = sourceLedgerEntryId;
        Amount = amount;
        Reason = reason;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; }
    public Guid TreasuryAccountId { get; }
    public Guid SourceLedgerEntryId { get; }
    public Money Amount { get; }
    public string Reason { get; }
    public DateTimeOffset CreatedAtUtc { get; }

    public static SdcAllocationHold Create(
        Guid sdcAccountId,
        LedgerEntry source,
        Money amount,
        string reason,
        DateTimeOffset createdAtUtc)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (sdcAccountId == Guid.Empty || source.TreasuryAccountId != sdcAccountId)
            throw new InvalidOperationException("The hold must belong to the SDC treasury account.");
        if (source.Status != LedgerEntryStatus.Posted)
            throw new InvalidOperationException("Only posted SDC movements can be held.");
        if (source.Direction != LedgerDirection.Receipt)
            throw new InvalidOperationException("Only collected SDC receipts can be held for later allocation.");
        if (amount <= Money.Zero || amount > source.Amount)
            throw new ArgumentOutOfRangeException(nameof(amount), "The held amount must be positive and cannot exceed the source receipt.");
        if (createdAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("A valid hold timestamp is required.", nameof(createdAtUtc));

        var normalizedReason = NormalizeRequired(reason, nameof(reason), 300);
        return new SdcAllocationHold(
            Guid.NewGuid(), sdcAccountId, source.Id, amount,
            normalizedReason, createdAtUtc.ToUniversalTime());
    }

    public static SdcAllocationHold Rehydrate(
        Guid id,
        Guid treasuryAccountId,
        Guid sourceLedgerEntryId,
        Money amount,
        string reason,
        DateTimeOffset createdAtUtc)
    {
        if (id == Guid.Empty || treasuryAccountId == Guid.Empty || sourceLedgerEntryId == Guid.Empty)
            throw new ArgumentException("Valid hold, account, and source identifiers are required.");
        if (amount <= Money.Zero || createdAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("A positive amount and valid hold timestamp are required.");
        return new SdcAllocationHold(
            id, treasuryAccountId, sourceLedgerEntryId, amount,
            NormalizeRequired(reason, nameof(reason), 300), createdAtUtc.ToUniversalTime());
    }

    private static string NormalizeRequired(string? value, string parameterName, int maxLength)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Length > maxLength || normalized.Any(char.IsControl))
            throw new ArgumentException($"A non-empty reason of at most {maxLength} characters is required.", parameterName);
        return normalized;
    }
}
