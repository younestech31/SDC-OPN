namespace NotaryPro.Domain.Treasury;

/// <summary>
/// Immutable audit event for an outgoing promoter cheque. Clearing only links
/// to an already-posted SDC disbursement; it never creates a ledger movement.
/// </summary>
public sealed class PromoterPaymentChequeEvent
{
    private PromoterPaymentChequeEvent(
        Guid id,
        Guid chequeId,
        Guid treasuryAccountId,
        int sequence,
        PromoterPaymentChequeEventType eventType,
        DateTimeOffset occurredAtUtc,
        DateTimeOffset recordedAtUtc,
        string? evidenceReference,
        string? notes,
        Guid? treasuryLedgerEntryId)
    {
        Id = id;
        ChequeId = chequeId;
        TreasuryAccountId = treasuryAccountId;
        Sequence = sequence;
        EventType = eventType;
        OccurredAtUtc = occurredAtUtc;
        RecordedAtUtc = recordedAtUtc;
        EvidenceReference = evidenceReference;
        Notes = notes;
        TreasuryLedgerEntryId = treasuryLedgerEntryId;
    }

    public Guid Id { get; }
    public Guid ChequeId { get; }
    public Guid TreasuryAccountId { get; }
    public int Sequence { get; }
    public PromoterPaymentChequeEventType EventType { get; }
    public DateTimeOffset OccurredAtUtc { get; }
    public DateTimeOffset RecordedAtUtc { get; }
    public string? EvidenceReference { get; }
    public string? Notes { get; }
    public Guid? TreasuryLedgerEntryId { get; }

    public static PromoterPaymentChequeEvent Create(
        Guid chequeId,
        Guid treasuryAccountId,
        int sequence,
        PromoterPaymentChequeEventType eventType,
        DateTimeOffset occurredAtUtc,
        DateTimeOffset recordedAtUtc,
        string? evidenceReference,
        string? notes,
        Guid? treasuryLedgerEntryId)
    {
        if (chequeId == Guid.Empty || treasuryAccountId == Guid.Empty || sequence <= 0)
            throw new ArgumentException("A valid cheque, treasury account and positive event sequence are required.");
        if (!Enum.IsDefined(eventType))
            throw new ArgumentOutOfRangeException(nameof(eventType));
        if (occurredAtUtc == DateTimeOffset.MinValue || recordedAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("Valid event timestamps are required.");
        if (sequence == 1 && eventType != PromoterPaymentChequeEventType.Issued)
            throw new InvalidOperationException("The first promoter cheque event must be Issued.");
        if (sequence > 1 && eventType == PromoterPaymentChequeEventType.Issued)
            throw new InvalidOperationException("Issued is only valid as the initial promoter cheque event.");

        var evidence = NormalizeOptional(evidenceReference, nameof(evidenceReference), 160);
        var reason = NormalizeOptional(notes, nameof(notes), 300);

        if ((eventType is PromoterPaymentChequeEventType.Delivered or PromoterPaymentChequeEventType.Cleared)
            && evidence is null)
            throw new ArgumentException("A documentary reference is required for delivery and clearing.", nameof(evidenceReference));

        if (eventType is PromoterPaymentChequeEventType.Returned
            or PromoterPaymentChequeEventType.Rejected
            or PromoterPaymentChequeEventType.Cancelled)
        {
            if (reason is null)
                throw new ArgumentException("A reason is required for returned, rejected or cancelled cheques.", nameof(notes));
        }

        if (eventType == PromoterPaymentChequeEventType.Cleared)
        {
            if (treasuryLedgerEntryId is not Guid entryId || entryId == Guid.Empty)
                throw new ArgumentException("A cleared promoter cheque must reference a posted SDC disbursement.");
        }
        else if (treasuryLedgerEntryId is not null)
        {
            throw new ArgumentException("Only a cleared promoter cheque may reference a treasury ledger entry.", nameof(treasuryLedgerEntryId));
        }

        return new PromoterPaymentChequeEvent(
            Guid.NewGuid(),
            chequeId,
            treasuryAccountId,
            sequence,
            eventType,
            occurredAtUtc.ToUniversalTime(),
            recordedAtUtc.ToUniversalTime(),
            evidence,
            reason,
            treasuryLedgerEntryId);
    }

    public static PromoterPaymentChequeEvent Rehydrate(
        Guid id,
        Guid chequeId,
        Guid treasuryAccountId,
        int sequence,
        PromoterPaymentChequeEventType eventType,
        DateTimeOffset occurredAtUtc,
        DateTimeOffset recordedAtUtc,
        string? evidenceReference,
        string? notes,
        Guid? treasuryLedgerEntryId)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("A valid promoter cheque event identifier is required.", nameof(id));

        var validated = Create(
            chequeId,
            treasuryAccountId,
            sequence,
            eventType,
            occurredAtUtc,
            recordedAtUtc,
            evidenceReference,
            notes,
            treasuryLedgerEntryId);
        return new PromoterPaymentChequeEvent(
            id,
            validated.ChequeId,
            validated.TreasuryAccountId,
            validated.Sequence,
            validated.EventType,
            validated.OccurredAtUtc,
            validated.RecordedAtUtc,
            validated.EvidenceReference,
            validated.Notes,
            validated.TreasuryLedgerEntryId);
    }

    public static bool IsAllowedTransition(
        PromoterPaymentChequeStatus current,
        PromoterPaymentChequeEventType next) =>
        (current, next) switch
        {
            (PromoterPaymentChequeStatus.Issued, PromoterPaymentChequeEventType.Delivered) => true,
            (PromoterPaymentChequeStatus.Issued, PromoterPaymentChequeEventType.Returned) => true,
            (PromoterPaymentChequeStatus.Issued, PromoterPaymentChequeEventType.Rejected) => true,
            (PromoterPaymentChequeStatus.Issued, PromoterPaymentChequeEventType.Cancelled) => true,
            (PromoterPaymentChequeStatus.Delivered, PromoterPaymentChequeEventType.Cleared) => true,
            (PromoterPaymentChequeStatus.Delivered, PromoterPaymentChequeEventType.Returned) => true,
            (PromoterPaymentChequeStatus.Delivered, PromoterPaymentChequeEventType.Rejected) => true,
            _ => false
        };

    public static PromoterPaymentChequeStatus ToStatus(PromoterPaymentChequeEventType eventType) =>
        eventType switch
        {
            PromoterPaymentChequeEventType.Issued => PromoterPaymentChequeStatus.Issued,
            PromoterPaymentChequeEventType.Delivered => PromoterPaymentChequeStatus.Delivered,
            PromoterPaymentChequeEventType.Cleared => PromoterPaymentChequeStatus.Cleared,
            PromoterPaymentChequeEventType.Returned => PromoterPaymentChequeStatus.Returned,
            PromoterPaymentChequeEventType.Rejected => PromoterPaymentChequeStatus.Rejected,
            PromoterPaymentChequeEventType.Cancelled => PromoterPaymentChequeStatus.Cancelled,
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
