namespace NotaryPro.Application.Abstractions;

public sealed record PromoterPaymentBatchSnapshot(
    Guid Id,
    Guid PromoterPartyId,
    string PromoterName,
    Guid TreasuryAccountId,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    PromoterPaymentBatchStatus Status,
    long TotalAmountCentimes,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ApprovedAtUtc,
    IReadOnlyList<PromoterPaymentBatchLineSnapshot> Lines);
