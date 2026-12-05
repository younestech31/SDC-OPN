namespace NotaryPro.Domain.Treasury;

/// <summary>
/// Append-only lifecycle event for an incoming bank-loan cheque.
/// Collected events must link to an actual posted SDC receipt.
/// </summary>
public sealed class IncomingLoanChequeEvent
{
    private IncomingLoanChequeEvent(
        Guid id,
        Guid chequeId,
        int sequence,
        IncomingLoanChequeEventType eventType,
        DateTimeOffset occurredAtUtc,
        DateTimeOffset recordedAtUtc,
        string? reference,
        string? notes,
        Guid? sdcLedgerEntryId,
        Guid? treasuryAccountId)
    {
        Id = id;
        ChequeId = chequeId;
        Sequence = sequence;
        EventType = eventType;
        OccurredAtUtc = occurredAtUtc;
        RecordedAtUtc = recordedAtUtc;
        Reference = reference;
        Notes = notes;
        SdcLedgerEntryId = sdcLedgerEntryId;
        TreasuryAccountId = treasuryAccountId;
    }

    public Guid Id { get; }
    public Guid ChequeId { get; }
    public int Sequence { get; }
    public IncomingLoanChequeEventType EventType { get; }
    public DateTimeOffset OccurredAtUtc { get; }
    public DateTimeOffset RecordedAtUtc { get; }
    public string? Reference { get; }
    public string? Notes { get; }
    public Guid? SdcLedgerEntryId { get; }
    public Guid? TreasuryAccountId { get; }

    public static IncomingLoanChequeEvent Create(
        Guid chequeId,
        int sequence,
        IncomingLoanChequeEventType eventType,
        DateTimeOffset occurredAtUtc,
        DateTimeOffset recordedAtUtc,
        string? reference,
        string? notes,
        Guid? sdcLedgerEntryId,
        Guid? treasuryAccountId)
    {
        if (chequeId == Guid.Empty || sequence <= 0)
            throw new ArgumentException("A valid cheque identifier and positive event sequence are required.");
        if (!Enum.IsDefined(eventType))
            throw new ArgumentOutOfRangeException(nameof(eventType));
        if (occurredAtUtc == DateTimeOffset.MinValue || recordedAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("Valid event timestamps are required.");

        var normalizedReference = NormalizeOptional(reference, nameof(reference), 120);
        var normalizedNotes = NormalizeOptional(notes, nameof(notes), 300);
        if (eventType == IncomingLoanChequeEventType.Deposited && string.IsNullOrWhiteSpace(normalizedReference))
            throw new ArgumentException("A bank deposit reference is required when recording cheque deposit.", nameof(reference));
        if ((eventType is IncomingLoanChequeEventType.Returned
            or IncomingLoanChequeEventType.Rejected
            or IncomingLoanChequeEventType.Cancelled)
            && string.IsNullOrWhiteSpace(normalizedNotes))
            throw new ArgumentException("A reason is required for returned, rejected, or cancelled cheques.", nameof(notes));

        if (eventType == IncomingLoanChequeEventType.Collected)
        {
            if (sdcLedgerEntryId is not Guid ledgerEntryId || ledgerEntryId == Guid.Empty
                || treasuryAccountId is not Guid accountId || accountId == Guid.Empty)
                throw new ArgumentException("A collected cheque must link to a posted SDC ledger entry and account.");
        }
        else if (sdcLedgerEntryId is not null || treasuryAccountId is not null)
        {
            throw new ArgumentException("Only a collected event may link to an SDC ledger entry.");
        }

        return new IncomingLoanChequeEvent(
            Guid.NewGuid(), chequeId, sequence, eventType,
            occurredAtUtc.ToUniversalTime(), recordedAtUtc.ToUniversalTime(),
            normalizedReference, normalizedNotes, sdcLedgerEntryId, treasuryAccountId);
    }

    public static IncomingLoanChequeEvent Rehydrate(
        Guid id,
        Guid chequeId,
        int sequence,
        IncomingLoanChequeEventType eventType,
        DateTimeOffset occurredAtUtc,
        DateTimeOffset recordedAtUtc,
        string? reference,
        string? notes,
        Guid? sdcLedgerEntryId,
        Guid? treasuryAccountId)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("A valid cheque event identifier is required.", nameof(id));
        var validated = Create(
            chequeId, sequence, eventType, occurredAtUtc, recordedAtUtc,
            reference, notes, sdcLedgerEntryId, treasuryAccountId);
        return new IncomingLoanChequeEvent(
            id, validated.ChequeId, validated.Sequence, validated.EventType,
            validated.OccurredAtUtc, validated.RecordedAtUtc, validated.Reference,
            validated.Notes, validated.SdcLedgerEntryId, validated.TreasuryAccountId);
    }

    public static bool IsAllowedTransition(
        IncomingLoanChequeStatus current,
        IncomingLoanChequeEventType next) =>
        (current, next) switch
        {
            (IncomingLoanChequeStatus.Received, IncomingLoanChequeEventType.Deposited) => true,
            (IncomingLoanChequeStatus.Received, IncomingLoanChequeEventType.Rejected) => true,
            (IncomingLoanChequeStatus.Received, IncomingLoanChequeEventType.Cancelled) => true,
            (IncomingLoanChequeStatus.Deposited, IncomingLoanChequeEventType.PendingCollection) => true,
            (IncomingLoanChequeStatus.Deposited, IncomingLoanChequeEventType.Returned) => true,
            (IncomingLoanChequeStatus.PendingCollection, IncomingLoanChequeEventType.Collected) => true,
            (IncomingLoanChequeStatus.PendingCollection, IncomingLoanChequeEventType.Returned) => true,
            (IncomingLoanChequeStatus.Returned, IncomingLoanChequeEventType.Deposited) => true,
            _ => false
        };

    public static IncomingLoanChequeStatus ToStatus(IncomingLoanChequeEventType eventType) =>
        eventType switch
        {
            IncomingLoanChequeEventType.Received => IncomingLoanChequeStatus.Received,
            IncomingLoanChequeEventType.Deposited => IncomingLoanChequeStatus.Deposited,
            IncomingLoanChequeEventType.PendingCollection => IncomingLoanChequeStatus.PendingCollection,
            IncomingLoanChequeEventType.Collected => IncomingLoanChequeStatus.Collected,
            IncomingLoanChequeEventType.Returned => IncomingLoanChequeStatus.Returned,
            IncomingLoanChequeEventType.Rejected => IncomingLoanChequeStatus.Rejected,
            IncomingLoanChequeEventType.Cancelled => IncomingLoanChequeStatus.Cancelled,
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
