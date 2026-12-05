using NotaryPro.Domain.Treasury;

namespace NotaryPro.Application.Workspace;

public interface IDepositSettlementService
{
    Task<DepositSettlement> PrepareAsync(
        Guid depositId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DepositSettlementSnapshot>> ListAsync(
        CancellationToken cancellationToken = default);

    Task<DepositSettlementChequeEvent> RecordChequeEventAsync(
        Guid chequeId,
        DepositSettlementChequeEventType eventType,
        DateTimeOffset occurredAtUtc,
        string? chequeNumber,
        DateOnly? chequeDate,
        string? evidenceReference,
        string? notes,
        Guid? treasuryLedgerEntryId,
        CancellationToken cancellationToken = default);
}
