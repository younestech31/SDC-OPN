using NotaryPro.Domain.Treasury;

namespace NotaryPro.Application.Abstractions;

public sealed record PromoterPaymentChequeLifecycleSnapshot(
    PromoterPaymentChequeSnapshot Cheque,
    PromoterPaymentChequeStatus Status,
    IReadOnlyList<PromoterPaymentChequeEvent> Events);
