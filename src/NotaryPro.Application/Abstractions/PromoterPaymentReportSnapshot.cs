namespace NotaryPro.Application.Abstractions;

public sealed record PromoterPaymentReportSnapshot(
    Guid BatchId,
    string PromoterName,
    string TreasuryAccountCode,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    DateTimeOffset ApprovedAtUtc,
    long TotalAmountCentimes,
    PromoterPaymentChequeSnapshot Cheque,
    IReadOnlyList<PromoterPaymentBatchLineSnapshot> Lines);
