using NotaryPro.Domain.Treasury;

namespace NotaryPro.Application.Abstractions;

public interface IOfficeDepositRepository
{
    Task<Guid> GetAccountIdAsync(TreasuryAccountCode accountCode, CancellationToken cancellationToken = default);
    Task AddAsync(OfficeDeposit deposit, CancellationToken cancellationToken = default);
    Task<OfficeDeposit?> GetAsync(Guid depositId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OfficeDeposit>> ListAsync(CancellationToken cancellationToken = default);
}
