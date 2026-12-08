using NotaryPro.Domain.Treasury;

namespace NotaryPro.Application.Abstractions;

public interface IDepositSettlementRepository
{
    Task AddAsync(
        DepositSettlement settlement,
        IReadOnlyList<DepositSettlementCheque> cheques,
        CancellationToken cancellationToken = default);

    Task<DepositSettlement?> GetByDepositIdAsync(
        Guid depositId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DepositSettlement>> ListAsync(CancellationToken cancellationToken = default);

    Task<DepositSettlementCheque?> GetChequeAsync(
        Guid chequeId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DepositSettlementCheque>> ListChequesAsync(
        Guid settlementId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DepositSettlementChequeEvent>> ListChequeEventsAsync(
        Guid chequeId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DepositSettlementChequeBatchEvent>> ListChequeBatchEventsAsync(
        Guid chequeId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Bulk event reads for workspace snapshots: one query for every settlement
    /// cheque instead of one query per cheque (PERF-01).
    /// </summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<DepositSettlementChequeEvent>>> ListAllChequeEventsByChequeAsync(
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, IReadOnlyList<DepositSettlementChequeBatchEvent>>> ListAllChequeBatchEventsByChequeAsync(
        CancellationToken cancellationToken = default);

    Task AppendChequeEventAsync(
        DepositSettlementChequeEvent chequeEvent,
        CancellationToken cancellationToken = default);
}
