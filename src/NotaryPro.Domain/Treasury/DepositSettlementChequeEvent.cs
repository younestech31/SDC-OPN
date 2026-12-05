namespace NotaryPro.Domain.Treasury;

/// <summary>
/// Append-only event describing issue, delivery, clearing, return, rejection,
/// or cancellation of a settlement cheque.
/// </summary>
public sealed class DepositSettlementChequeEvent
{
    private DepositSettlementChequeEvent(
        Guid id,
        Guid chequeId,
        int sequence,
        DepositSettlementChequeEventType eventType,
        DateTimeOffset occurredAtUtc,
        DateTimeOffset recordedAtUtc,
        string? chequeNumber,
        DateOnly? chequeDate,
        string? evidenceReference,
        string? notes,
        Guid? treasuryLedgerEntryId)
    {
        Id = id;
        ChequeId = chequeId;
        Sequence = sequence;
        EventType = eventType;
        OccurredAtUtc = occurredAtUtc;
        RecordedAtUtc = recordedAtUtc;
        ChequeNumber = chequeNumber;
        ChequeDate = chequeDate;
        EvidenceReference = evidenceReference;
        Notes = notes;
        TreasuryLedgerEntryId = treasuryLedgerEntryId;
    }

    public Guid Id { get; }
    public Guid ChequeId { get; }
    public int Sequence { get; }
    public DepositSettlementChequeEventType EventType { get; }
    public DateTimeOffset OccurredAtUtc { get; }
    public DateTimeOffset RecordedAtUtc { get; }
    public string? ChequeNumber { get; }
    public DateOnly? ChequeDate { get; }
    public string? EvidenceReference { get; }
    public string? Notes { get; }
    public Guid? TreasuryLedgerEntryId { get; }

    public static DepositSettlementChequeEvent Create(
        Guid chequeId,
        int sequence,
        DepositSettlementChequeEventType eventType,
        DateTimeOffset occurredAtUtc,
        DateTimeOffset recordedAtUtc,
        string? chequeNumber,
        DateOnly? chequeDate,
        string? evidenceReference,
        string? notes,
        Guid? treasuryLedgerEntryId)
    {
        if (chequeId == Guid.Empty || sequence <= 0)
            throw new ArgumentException("A valid cheque and positive event sequence are required.");
        if (!Enum.IsDefined(eventType))
            throw new ArgumentOutOfRangeException(nameof(eventType));
        if (occurredAtUtc == DateTimeOffset.MinValue || recordedAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("Valid event timestamps are required.");

        var number = NormalizeOptional(chequeNumber, nameof(chequeNumber), 40);
        var evidence = NormalizeOptional(evidenceReference, nameof(evidenceReference), 160);
        var reason = NormalizeOptional(notes, nameof(notes), 300);

        if (eventType == DepositSettlementChequeEventType.Issued
            && (number is null || chequeDate is null || chequeDate == DateOnly.MinValue))
            throw new ArgumentException("Issuing a cheque requires its number and date.");
        if (eventType == DepositSettlementChequeEventType.Delivered && evidence is null)
            throw new ArgumentException("Cheque delivery requires a delivery reference.");
        if (eventType == DepositSettlementChequeEventType.Cleared
            && (treasuryLedgerEntryId is null || treasuryLedgerEntryId == Guid.Empty || evidence is null))
            throw new ArgumentException("Clearing a cheque requires the posted treasury ledger entry and its evidence reference.");
        if ((eventType is DepositSettlementChequeEventType.Returned
            or DepositSettlementChequeEventType.Rejected
            or DepositSettlementChequeEventType.Cancelled) && reason is null)
            throw new ArgumentException("A reason is required for returned, rejected, or cancelled cheques.");
        if (eventType != DepositSettlementChequeEventType.Cleared && treasuryLedgerEntryId is not null)
            throw new ArgumentException("Only a cleared cheque may reference a treasury ledger entry.");

        return new DepositSettlementChequeEvent(
            Guid.NewGuid(), chequeId, sequence, eventType,
            occurredAtUtc.ToUniversalTime(), recordedAtUtc.ToUniversalTime(),
            number, chequeDate, evidence, reason, treasuryLedgerEntryId);
    }

    public static DepositSettlementChequeEvent Rehydrate(
        Guid id,
        Guid chequeId,
        int sequence,
        DepositSettlementChequeEventType eventType,
        DateTimeOffset occurredAtUtc,
        DateTimeOffset recordedAtUtc,
        string? chequeNumber,
        DateOnly? chequeDate,
        string? evidenceReference,
        string? notes,
        Guid? treasuryLedgerEntryId)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("A valid cheque event identifier is required.", nameof(id));
        var validated = Create(
            chequeId, sequence, eventType, occurredAtUtc, recordedAtUtc,
            chequeNumber, chequeDate, evidenceReference, notes, treasuryLedgerEntryId);
        return new DepositSettlementChequeEvent(
            id, validated.ChequeId, validated.Sequence, validated.EventType,
            validated.OccurredAtUtc, validated.RecordedAtUtc, validated.ChequeNumber,
            validated.ChequeDate, validated.EvidenceReference, validated.Notes,
            validated.TreasuryLedgerEntryId);
    }

    public static bool IsAllowedTransition(
        DepositSettlementChequeStatus current,
        DepositSettlementChequeEventType next) =>
        (current, next) switch
        {
            (DepositSettlementChequeStatus.Draft, DepositSettlementChequeEventType.Issued) => true,
            (DepositSettlementChequeStatus.Issued, DepositSettlementChequeEventType.Delivered) => true,
            (DepositSettlementChequeStatus.Issued, DepositSettlementChequeEventType.Returned) => true,
            (DepositSettlementChequeStatus.Issued, DepositSettlementChequeEventType.Rejected) => true,
            (DepositSettlementChequeStatus.Issued, DepositSettlementChequeEventType.Cancelled) => true,
            (DepositSettlementChequeStatus.Delivered, DepositSettlementChequeEventType.Cleared) => true,
            (DepositSettlementChequeStatus.Delivered, DepositSettlementChequeEventType.Returned) => true,
            (DepositSettlementChequeStatus.Delivered, DepositSettlementChequeEventType.Rejected) => true,
            (DepositSettlementChequeStatus.Returned, DepositSettlementChequeEventType.Issued) => true,
            (DepositSettlementChequeStatus.Rejected, DepositSettlementChequeEventType.Issued) => true,
            _ => false
        };

    public static DepositSettlementChequeStatus ToStatus(DepositSettlementChequeEventType eventType) =>
        eventType switch
        {
            DepositSettlementChequeEventType.Issued => DepositSettlementChequeStatus.Issued,
            DepositSettlementChequeEventType.Delivered => DepositSettlementChequeStatus.Delivered,
            DepositSettlementChequeEventType.Cleared => DepositSettlementChequeStatus.Cleared,
            DepositSettlementChequeEventType.Returned => DepositSettlementChequeStatus.Returned,
            DepositSettlementChequeEventType.Rejected => DepositSettlementChequeStatus.Rejected,
            DepositSettlementChequeEventType.Cancelled => DepositSettlementChequeStatus.Cancelled,
            _ => throw new ArgumentOutOfRangeException(nameof(eventType))
        };

    private static string? NormalizeOptional(string? value, string parameterName, int maxLength)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrEmpty(normalized))
            return null;
        if (normalized.Length > maxLength || normalized.Any(char.IsControl))
            throw new ArgumentException($"Maximum length is {maxLength} characters and control characters are not allowed.", parameterName);
        return normalized;
    }
}
