using NotaryPro.Domain.Treasury;

namespace NotaryPro.Application.Abstractions;

public interface ITaxVerificationRepository
{
    Task AddAsync(TaxVerification verification, CancellationToken cancellationToken = default);
    Task<TaxVerification?> GetByDepositIdAsync(Guid depositId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TaxVerification>> ListAsync(CancellationToken cancellationToken = default);
}
