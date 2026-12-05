using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Workspace;

public sealed class TaxVerificationService(
    IOfficeDepositRepository deposits,
    ITaxVerificationRepository verifications,
    IClock clock) : ITaxVerificationService
{
    private readonly IOfficeDepositRepository _deposits =
        deposits ?? throw new ArgumentNullException(nameof(deposits));
    private readonly ITaxVerificationRepository _verifications =
        verifications ?? throw new ArgumentNullException(nameof(verifications));
    private readonly IClock _clock =
        clock ?? throw new ArgumentNullException(nameof(clock));

    public async Task<TaxVerification> RegisterAsync(
        Guid depositId,
        string documentReference,
        DateOnly documentDate,
        Guid taxOfficePartyId,
        Money documentedDebtAmount,
        string? notes,
        CancellationToken cancellationToken = default)
    {
        var deposit = await _deposits.GetAsync(depositId, cancellationToken)
            ?? throw new KeyNotFoundException($"Deposit '{depositId}' does not exist.");
        if (deposit.Status != OfficeDepositStatus.PendingTaxVerification)
            throw new InvalidOperationException("Tax verification can be recorded only while the deposit is pending verification.");

        var verification = TaxVerification.Create(
            depositId, documentReference, documentDate,
            taxOfficePartyId, documentedDebtAmount, notes, _clock.UtcNow);
        await _verifications.AddAsync(verification, cancellationToken);
        return verification;
    }

    public Task<TaxVerification?> GetByDepositIdAsync(
        Guid depositId,
        CancellationToken cancellationToken = default) =>
        _verifications.GetByDepositIdAsync(depositId, cancellationToken);

    public Task<IReadOnlyList<TaxVerification>> ListAsync(CancellationToken cancellationToken = default) =>
        _verifications.ListAsync(cancellationToken);
}
