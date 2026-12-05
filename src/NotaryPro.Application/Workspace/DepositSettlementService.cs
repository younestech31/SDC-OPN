using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;

namespace NotaryPro.Application.Workspace;

public sealed class DepositSettlementService(
    IOfficeDepositRepository deposits,
    ITaxVerificationRepository verifications,
    IDepositSettlementRepository settlements,
    IClock clock) : IDepositSettlementService
{
    private readonly IOfficeDepositRepository _deposits =
        deposits ?? throw new ArgumentNullException(nameof(deposits));
    private readonly ITaxVerificationRepository _verifications =
        verifications ?? throw new ArgumentNullException(nameof(verifications));
    private readonly IDepositSettlementRepository _settlements =
        settlements ?? throw new ArgumentNullException(nameof(settlements));
    private readonly IClock _clock =
        clock ?? throw new ArgumentNullException(nameof(clock));

    public async Task<DepositSettlement> PrepareAsync(
        Guid depositId,
        CancellationToken cancellationToken = default)
    {
        var deposit = await _deposits.GetAsync(depositId, cancellationToken)
            ?? throw new KeyNotFoundException($"Deposit '{depositId}' does not exist.");
        if (deposit.Status != OfficeDepositStatus.TaxVerified)
            throw new InvalidOperationException("A deposit must be tax-verified before settlement.");

        var verification = await _verifications.GetByDepositIdAsync(depositId, cancellationToken)
            ?? throw new InvalidOperationException("The verified tax document is missing for this deposit.");

        var settlement = DepositSettlement.Create(deposit, verification, _clock.UtcNow);
        var cheques = new List<DepositSettlementCheque>(capacity: 2);

        if (settlement.TaxAmount > NotaryPro.Domain.ValueObjects.Money.Zero)
        {
            cheques.Add(DepositSettlementCheque.Create(
                settlement, deposit, verification.TaxOfficePartyId,
                DepositSettlementChequeType.Tax, _clock.UtcNow));
        }

        if (settlement.NetAmount > NotaryPro.Domain.ValueObjects.Money.Zero)
        {
            cheques.Add(DepositSettlementCheque.Create(
                settlement, deposit, deposit.RightsHolderPartyId,
                DepositSettlementChequeType.Net, _clock.UtcNow));
        }

        if (cheques.Count == 0)
            throw new InvalidOperationException("A settlement must produce at least one positive-value cheque.");

        await _settlements.AddAsync(settlement, cheques, cancellationToken);
        return settlement;
    }

    public async Task<IReadOnlyList<DepositSettlementSnapshot>> ListAsync(
        CancellationToken cancellationToken = default)
    {
        var settlements = await _settlements.ListAsync(cancellationToken);
        var snapshots = new List<DepositSettlementSnapshot>(settlements.Count);

        foreach (var settlement in settlements)
        {
            var cheques = await _settlements.ListChequesAsync(settlement.Id, cancellationToken);
            var chequeSnapshots = new List<DepositSettlementChequeSnapshot>(cheques.Count);
            foreach (var cheque in cheques)
            {
                var events = await _settlements.ListChequeEventsAsync(cheque.Id, cancellationToken);
                var batchEvents = await _settlements.ListChequeBatchEventsAsync(cheque.Id, cancellationToken);
                var latest = events.OrderBy(item => item.Sequence).LastOrDefault();
                var latestBatchEvent = batchEvents.OrderBy(item => item.Sequence).LastOrDefault();
                var latestIssue = events.LastOrDefault(item =>
                    item.EventType == DepositSettlementChequeEventType.Issued);
                var useBatchEvent = latestBatchEvent is not null
                    && (latest is null || latestBatchEvent.Sequence > latest.Sequence);
                var status = useBatchEvent
                    ? latestBatchEvent!.EventType == DepositSettlementChequeBatchEventType.PaidThroughPromoterBatch
                        ? DepositSettlementChequeStatus.PaidThroughPromoterBatch
                        : DepositSettlementChequeStatus.ConsolidatedIntoPromoterBatch
                    : latest is null
                        ? DepositSettlementChequeStatus.Draft
                        : DepositSettlementChequeEvent.ToStatus(latest.EventType);
                chequeSnapshots.Add(new DepositSettlementChequeSnapshot(
                    cheque,
                    status,
                    latestIssue?.ChequeNumber,
                    latestIssue?.ChequeDate,
                    useBatchEvent ? latestBatchEvent!.EvidenceReference : latest?.EvidenceReference,
                    useBatchEvent ? null : latest?.Notes,
                    useBatchEvent ? latestBatchEvent!.PromoterPaymentBatchId : null,
                    useBatchEvent ? latestBatchEvent!.PromoterPaymentChequeId : null));
            }

            snapshots.Add(new DepositSettlementSnapshot(settlement, chequeSnapshots));
        }

        return snapshots;
    }

    public async Task<DepositSettlementChequeEvent> RecordChequeEventAsync(
        Guid chequeId,
        DepositSettlementChequeEventType eventType,
        DateTimeOffset occurredAtUtc,
        string? chequeNumber,
        DateOnly? chequeDate,
        string? evidenceReference,
        string? notes,
        Guid? treasuryLedgerEntryId,
        CancellationToken cancellationToken = default)
    {
        var cheque = await _settlements.GetChequeAsync(chequeId, cancellationToken)
            ?? throw new KeyNotFoundException($"Settlement cheque '{chequeId}' does not exist.");
        var events = await _settlements.ListChequeEventsAsync(chequeId, cancellationToken);
        var batchEvents = await _settlements.ListChequeBatchEventsAsync(chequeId, cancellationToken);
        if (batchEvents.Count > 0)
            throw new InvalidOperationException("A net cheque consolidated into a promoter batch cannot be issued or cleared individually.");
        var latest = events.OrderBy(item => item.Sequence).LastOrDefault();
        var currentStatus = latest is null
            ? DepositSettlementChequeStatus.Draft
            : DepositSettlementChequeEvent.ToStatus(latest.EventType);

        if (!DepositSettlementChequeEvent.IsAllowedTransition(currentStatus, eventType))
            throw new InvalidOperationException($"Cheque status cannot transition from {currentStatus} to {eventType}.");

        var chequeEvent = DepositSettlementChequeEvent.Create(
            cheque.Id,
            (latest?.Sequence ?? 0) + 1,
            eventType,
            occurredAtUtc,
            _clock.UtcNow,
            chequeNumber,
            chequeDate,
            evidenceReference,
            notes,
            treasuryLedgerEntryId);

        await _settlements.AppendChequeEventAsync(chequeEvent, cancellationToken);
        return chequeEvent;
    }
}
