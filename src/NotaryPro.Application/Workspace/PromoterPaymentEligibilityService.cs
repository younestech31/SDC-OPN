using NotaryPro.Application.Abstractions;

namespace NotaryPro.Application.Workspace;

public sealed class PromoterPaymentEligibilityService(
    IPromoterPaymentEligibilityRepository repository) : IPromoterPaymentEligibilityService
{
    private readonly IPromoterPaymentEligibilityRepository _repository =
        repository ?? throw new ArgumentNullException(nameof(repository));

    public Task<PromoterPaymentEligibilityResult> GetCandidatesAsync(
        Guid promoterPartyId,
        DateOnly periodStart,
        DateOnly periodEnd,
        CancellationToken cancellationToken = default)
    {
        if (promoterPartyId == Guid.Empty)
            throw new ArgumentException("A promoter is required.", nameof(promoterPartyId));
        if (periodStart == DateOnly.MinValue || periodEnd == DateOnly.MinValue || periodEnd < periodStart)
            throw new ArgumentException("A valid period start and end are required.");

        return _repository.GetCandidatesAsync(
            promoterPartyId, periodStart, periodEnd, cancellationToken);
    }
}
