using NotaryPro.Application.Abstractions;

namespace NotaryPro.Application.Workspace;

public interface IPromoterPaymentEligibilityService
{
    Task<PromoterPaymentEligibilityResult> GetCandidatesAsync(
        Guid promoterPartyId,
        DateOnly periodStart,
        DateOnly periodEnd,
        CancellationToken cancellationToken = default);
}
