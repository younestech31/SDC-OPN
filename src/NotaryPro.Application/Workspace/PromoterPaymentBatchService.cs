using NotaryPro.Application.Abstractions;

namespace NotaryPro.Application.Workspace;

public sealed class PromoterPaymentBatchService(
    IPromoterPaymentEligibilityService eligibilityService,
    IPromoterPaymentBatchRepository repository) : IPromoterPaymentBatchService
{
    private readonly IPromoterPaymentEligibilityService _eligibilityService =
        eligibilityService ?? throw new ArgumentNullException(nameof(eligibilityService));
    private readonly IPromoterPaymentBatchRepository _repository =
        repository ?? throw new ArgumentNullException(nameof(repository));

    public async Task<PromoterPaymentBatchSnapshot> CreateDraftAsync(
        Guid promoterPartyId,
        DateOnly periodStart,
        DateOnly periodEnd,
        CancellationToken cancellationToken = default)
    {
        if (promoterPartyId == Guid.Empty)
            throw new ArgumentException("A promoter is required.", nameof(promoterPartyId));
        if (periodStart == DateOnly.MinValue || periodEnd == DateOnly.MinValue || periodEnd < periodStart)
            throw new ArgumentException("A valid batch period is required.");

        var eligibility = await _eligibilityService.GetCandidatesAsync(
            promoterPartyId, periodStart, periodEnd, cancellationToken);
        if (eligibility.EligibleCandidates.Count == 0)
            throw new InvalidOperationException("No collected and allocated SDC amounts are currently eligible for this promoter and period.");

        return await _repository.CreateDraftAsync(eligibility, cancellationToken);
    }

    public Task<IReadOnlyList<PromoterPaymentBatchSnapshot>> ListAsync(
        CancellationToken cancellationToken = default) =>
        _repository.ListAsync(cancellationToken);

    public Task<PromoterPaymentBatchSnapshot?> GetAsync(
        Guid batchId,
        CancellationToken cancellationToken = default)
    {
        if (batchId == Guid.Empty)
            throw new ArgumentException("A valid batch identifier is required.", nameof(batchId));
        return _repository.GetAsync(batchId, cancellationToken);
    }

    public Task<PromoterPaymentBatchSnapshot> ReviewLineAsync(
        Guid batchId,
        Guid lineId,
        PromoterPaymentBatchLineDecision decision,
        long proposedAmountCentimes,
        string? reason,
        CancellationToken cancellationToken = default)
    {
        if (batchId == Guid.Empty || lineId == Guid.Empty)
            throw new ArgumentException("Valid batch and line identifiers are required.");
        if (!Enum.IsDefined(decision))
            throw new ArgumentOutOfRangeException(nameof(decision));
        if (proposedAmountCentimes <= 0)
            throw new ArgumentOutOfRangeException(nameof(proposedAmountCentimes), "The proposed amount must be positive.");

        var normalizedReason = reason?.Trim();
        if (decision is PromoterPaymentBatchLineDecision.Excluded or PromoterPaymentBatchLineDecision.Deferred
            && string.IsNullOrWhiteSpace(normalizedReason))
            throw new ArgumentException("An explicit reason is required when excluding or deferring an item.", nameof(reason));

        if (normalizedReason?.Length > 300)
            throw new ArgumentException("The review reason cannot exceed 300 characters.", nameof(reason));

        return _repository.ReviewLineAsync(
            batchId, lineId, decision, proposedAmountCentimes, normalizedReason, cancellationToken);
    }

    public Task<PromoterPaymentBatchSnapshot> ApproveAsync(
        Guid batchId,
        CancellationToken cancellationToken = default)
    {
        if (batchId == Guid.Empty)
            throw new ArgumentException("A valid batch identifier is required.", nameof(batchId));
        return _repository.ApproveAsync(batchId, cancellationToken);
    }
}
