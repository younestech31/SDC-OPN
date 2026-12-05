using NotaryPro.Domain.Treasury;

namespace NotaryPro.Application.Abstractions;

public interface IPromoterPaymentChequeRepository
{
    Task<PromoterPaymentChequeSnapshot> IssueAsync(
        Guid batchId,
        string chequeNumber,
        DateOnly chequeDate,
        CancellationToken cancellationToken = default);

    Task<PromoterPaymentChequeSnapshot?> GetByBatchIdAsync(
        Guid batchId,
        CancellationToken cancellationToken = default);

    Task<PromoterPaymentChequeLifecycleSnapshot?> GetLifecycleByBatchIdAsync(
        Guid batchId,
        CancellationToken cancellationToken = default);

    Task<PromoterPaymentChequeLifecycleSnapshot?> GetLifecycleByIdAsync(
        Guid chequeId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PromoterPaymentChequeLifecycleSnapshot>> ListAllLifecyclesAsync(
        CancellationToken cancellationToken = default);

    Task AddEventAsync(
        PromoterPaymentChequeEvent chequeEvent,
        CancellationToken cancellationToken = default);
}
