using NotaryPro.Domain.Treasury;

namespace NotaryPro.Application.Abstractions;

public interface IIncomingLoanChequeRepository
{
    Task AddAsync(
        IncomingLoanCheque cheque,
        IncomingLoanChequeEvent receivedEvent,
        CancellationToken cancellationToken = default);

    Task AddEventAsync(
        IncomingLoanChequeEvent chequeEvent,
        CancellationToken cancellationToken = default);

    Task<IncomingLoanChequeSnapshot?> GetAsync(
        Guid chequeId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<IncomingLoanChequeSnapshot>> ListAsync(
        CancellationToken cancellationToken = default);

    Task<Guid> GetSdcAccountIdAsync(CancellationToken cancellationToken = default);
}
