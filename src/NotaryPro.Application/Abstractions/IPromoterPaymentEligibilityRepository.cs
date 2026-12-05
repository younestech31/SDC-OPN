namespace NotaryPro.Application.Abstractions;

public interface IPromoterPaymentEligibilityRepository
{
    Task<PromoterPaymentEligibilityResult> GetCandidatesAsync(
        Guid promoterPartyId,
        DateOnly periodStart,
        DateOnly periodEnd,
        CancellationToken cancellationToken = default);
}
