using NotaryPro.Application.Abstractions;

namespace NotaryPro.Application.Workspace;

public interface IPromoterPaymentBatchService
{
    Task<PromoterPaymentBatchSnapshot> CreateDraftAsync(
        Guid promoterPartyId,
        DateOnly periodStart,
        DateOnly periodEnd,
        CancellationToken cancellationToken = default);

    Task<PromoterPaymentBatchSnapshot> CreateDraftAsync(
        Guid promoterPartyId,
        DateOnly periodStart,
        DateOnly periodEnd,
        IReadOnlySet<Guid>? selectedCandidateIds,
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
