using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Abstractions;

public sealed record PromoterPaymentEligibilityResult(
    Guid PromoterPartyId,
    string PromoterName,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    IReadOnlyList<PromoterPaymentCandidate> EligibleCandidates,
    IReadOnlyList<PromoterPaymentBlockedItem> BlockedItems,
    Money TotalEligibleAmount);
