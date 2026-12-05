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

    Task AppendChequeEventAsync(
        DepositSettlementChequeEvent chequeEvent,
        CancellationToken cancellationToken = default);
}
