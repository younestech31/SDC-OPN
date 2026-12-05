using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Workspace;

public interface ITaxVerificationService
{
    Task<TaxVerification> RegisterAsync(
        Guid depositId,
        string documentReference,
        DateOnly documentDate,
        Guid taxOfficePartyId,
        Money documentedDebtAmount,
        string? notes,
        CancellationToken cancellationToken = default);

    Task<TaxVerification?> GetByDepositIdAsync(Guid depositId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TaxVerification>> ListAsync(CancellationToken cancellationToken = default);
}
