namespace NotaryPro.Application.Abstractions;

public interface IPromoterPaymentBatchRepository
{
    Task<PromoterPaymentBatchSnapshot> CreateDraftAsync(
        PromoterPaymentEligibilityResult eligibility,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PromoterPaymentBatchSnapshot>> ListAsync(
        CancellationToken cancellationToken = default);

    Task<PromoterPaymentBatchSnapshot?> GetAsync(
        Guid batchId,
        CancellationToken cancellationToken = default);

    Task<PromoterPaymentBatchSnapshot> ReviewLineAsync(
        Guid batchId,
        Guid lineId,
        PromoterPaymentBatchLineDecision decision,
        long proposedAmountCentimes,
        string? reason,
        CancellationToken cancellationToken = default);

    Task<PromoterPaymentBatchSnapshot> ApproveAsync(
        Guid batchId,
        CancellationToken cancellationToken = default);

    Task<PromoterPaymentBatchSnapshot> CancelDraftAsync(
        Guid batchId,
        CancellationToken cancellationToken = default);
}
