namespace NotaryPro.Domain.Treasury;

/// <summary>
/// Immutable link between an individual net settlement cheque and the
/// promoter batch cheque through which it is reserved or eventually paid.
/// It deliberately does not carry a ledger-entry id: one aggregate SDC
/// disbursement must never be repeated across individual deposits.
/// </summary>
public sealed record DepositSettlementChequeBatchEvent(
    Guid Id,
    Guid ChequeId,
    Guid TreasuryAccountId,
    int Sequence,
    DepositSettlementChequeBatchEventType EventType,
    DateTimeOffset OccurredAtUtc,
    DateTimeOffset RecordedAtUtc,
    Guid PromoterPaymentBatchId,
    Guid PromoterPaymentBatchLineId,
    Guid? PromoterPaymentChequeId,
    string? EvidenceReference);
