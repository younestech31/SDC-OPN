using NotaryPro.Domain.Treasury;
using NotaryPro.Application.Abstractions;

namespace NotaryPro.Application.Workspace;

public interface IPromoterPaymentChequeService
{
    Task<PromoterPaymentChequeSnapshot> IssueAsync(
        Guid batchId,
        string chequeNumber,
        DateOnly chequeDate,
        CancellationToken cancellationToken = default);

    Task<PromoterPaymentReportSnapshot> GetReportAsync(
        Guid batchId,
        CancellationToken cancellationToken = default);

    Task<PromoterPaymentChequeLifecycleSnapshot?> GetLifecycleAsync(
        Guid batchId,
        CancellationToken cancellationToken = default);

    Task<PromoterPaymentChequeLifecycleSnapshot?> GetLifecycleByChequeIdAsync(
        Guid chequeId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PromoterPaymentChequeLifecycleSnapshot>> ListAllLifecyclesAsync(
        CancellationToken cancellationToken = default);

    Task<PromoterPaymentChequeEvent> RecordLifecycleEventAsync(
        Guid batchId,
        PromoterPaymentChequeEventType eventType,
        string? evidenceReference,
        string? notes,
        Guid? sdcLedgerEntryId = null,
        CancellationToken cancellationToken = default);

    Task<PromoterPaymentChequeEvent> RecordLifecycleEventByChequeIdAsync(
        Guid chequeId,
        PromoterPaymentChequeEventType eventType,
        string? evidenceReference,
        string? notes,
        Guid? sdcLedgerEntryId = null,
        CancellationToken cancellationToken = default);
}
