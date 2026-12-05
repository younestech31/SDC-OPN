using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;

namespace NotaryPro.Application.Workspace;

public sealed class PromoterPaymentChequeService(
    IPromoterPaymentBatchService batches,
    IPromoterPaymentChequeRepository cheques) : IPromoterPaymentChequeService
{
    private readonly IPromoterPaymentBatchService _batches =
        batches ?? throw new ArgumentNullException(nameof(batches));
    private readonly IPromoterPaymentChequeRepository _cheques =
        cheques ?? throw new ArgumentNullException(nameof(cheques));

    public async Task<PromoterPaymentChequeSnapshot> IssueAsync(
        Guid batchId,
        string chequeNumber,
        DateOnly chequeDate,
        CancellationToken cancellationToken = default)
    {
        if (batchId == Guid.Empty)
            throw new ArgumentException("A valid approved batch is required.", nameof(batchId));

        var normalizedNumber = chequeNumber?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedNumber)
            || normalizedNumber.Length > 40
            || normalizedNumber.Any(char.IsControl))
            throw new ArgumentException("A cheque number of 1 to 40 printable characters is required.", nameof(chequeNumber));
        if (chequeDate == DateOnly.MinValue)
            throw new ArgumentException("A valid cheque date is required.", nameof(chequeDate));

        var batch = await _batches.GetAsync(batchId, cancellationToken)
            ?? throw new KeyNotFoundException("The selected promoter batch does not exist.");
        if (batch.Status != PromoterPaymentBatchStatus.Approved)
            throw new InvalidOperationException("A promoter cheque can only be issued for an approved batch.");

        var included = batch.Lines
            .Where(item => item.Decision == PromoterPaymentBatchLineDecision.Included)
            .ToArray();
        var allocationTotal = included
            .Where(item => item.SourceType != PromoterPaymentCandidateSourceType.DepositNet)
            .Aggregate(0L, (sum, item) => checked(sum + item.ProposedAmountCentimes));
        var netDepositTotal = included
            .Where(item => item.SourceType == PromoterPaymentCandidateSourceType.DepositNet)
            .Aggregate(0L, (sum, item) => checked(sum + item.ProposedAmountCentimes));
        var total = checked(allocationTotal + netDepositTotal);
        if (included.Length == 0 && batch.Lines.Count > 0)
            throw new InvalidDataException("The approved batch contains no included allocation lines.");
        if (batch.Lines.Count == 0 && batch.TotalAmountCentimes <= 0)
            throw new InvalidDataException("The approved batch contains no payable items.");
        if (total > batch.TotalAmountCentimes || batch.TotalAmountCentimes <= 0)
            throw new InvalidDataException("The approved batch line total exceeds or does not match its stored total.");
        // The repository snapshot combines allocation and net-deposit lines.
        // For net deposits AllocationEntryId is null, which distinguishes the
        // immutable cheque line from an ordinary client allocation.
        if (total != batch.TotalAmountCentimes)
            throw new InvalidDataException("The approved batch total does not match its included allocation and net-deposit lines.");

        return await _cheques.IssueAsync(
            batchId, normalizedNumber, chequeDate, cancellationToken);
    }

    public async Task<PromoterPaymentReportSnapshot> GetReportAsync(
        Guid batchId,
        CancellationToken cancellationToken = default)
    {
        if (batchId == Guid.Empty)
            throw new ArgumentException("A valid batch identifier is required.", nameof(batchId));

        var batch = await _batches.GetAsync(batchId, cancellationToken)
            ?? throw new KeyNotFoundException("The selected promoter batch does not exist.");
        if (batch.Status != PromoterPaymentBatchStatus.Approved || batch.ApprovedAtUtc is null)
            throw new InvalidOperationException("A report can only be produced from an approved promoter batch.");

        var cheque = await _cheques.GetByBatchIdAsync(batchId, cancellationToken)
            ?? throw new InvalidOperationException("The promoter cheque has not been registered for this batch.");

        var lines = batch.Lines
            .Where(item => item.Decision == PromoterPaymentBatchLineDecision.Included)
            .OrderBy(item => item.SourceDate)
            .ThenBy(item => item.AllocationDate)
            .ThenBy(item => item.OfficeFileReference, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Id)
            .ToArray();
        var total = lines.Aggregate(0L, (sum, item) => checked(sum + item.ProposedAmountCentimes));
        if (total <= 0 || total != batch.TotalAmountCentimes || total != cheque.AmountCentimes)
            throw new InvalidDataException("The report total, approved batch total and cheque amount do not match.");

        return new PromoterPaymentReportSnapshot(
            batch.Id,
            batch.PromoterName,
            cheque.TreasuryAccountCode,
            batch.PeriodStart,
            batch.PeriodEnd,
            batch.ApprovedAtUtc.Value,
            total,
            cheque,
            lines);
    }

    public Task<PromoterPaymentChequeLifecycleSnapshot?> GetLifecycleAsync(
        Guid batchId,
        CancellationToken cancellationToken = default)
    {
        if (batchId == Guid.Empty)
            throw new ArgumentException("A valid batch identifier is required.", nameof(batchId));

        return _cheques.GetLifecycleByBatchIdAsync(batchId, cancellationToken);
    }

    public Task<PromoterPaymentChequeLifecycleSnapshot?> GetLifecycleByChequeIdAsync(
        Guid chequeId,
        CancellationToken cancellationToken = default)
    {
        if (chequeId == Guid.Empty)
            throw new ArgumentException("A valid cheque identifier is required.", nameof(chequeId));

        return _cheques.GetLifecycleByIdAsync(chequeId, cancellationToken);
    }

    public Task<IReadOnlyList<PromoterPaymentChequeLifecycleSnapshot>> ListAllLifecyclesAsync(
        CancellationToken cancellationToken = default) =>
        _cheques.ListAllLifecyclesAsync(cancellationToken);

    public async Task<PromoterPaymentChequeEvent> RecordLifecycleEventAsync(
        Guid batchId,
        PromoterPaymentChequeEventType eventType,
        string? evidenceReference,
        string? notes,
        Guid? sdcLedgerEntryId = null,
        CancellationToken cancellationToken = default)
    {
        if (batchId == Guid.Empty)
            throw new ArgumentException("A valid batch identifier is required.", nameof(batchId));

        var lifecycle = await _cheques.GetLifecycleByBatchIdAsync(batchId, cancellationToken)
            ?? throw new KeyNotFoundException("The promoter cheque has not been issued for this batch.");
        return await AppendLifecycleEventAsync(
            lifecycle, eventType, evidenceReference, notes, sdcLedgerEntryId, cancellationToken);
    }

    public async Task<PromoterPaymentChequeEvent> RecordLifecycleEventByChequeIdAsync(
        Guid chequeId,
        PromoterPaymentChequeEventType eventType,
        string? evidenceReference,
        string? notes,
        Guid? sdcLedgerEntryId = null,
        CancellationToken cancellationToken = default)
    {
        if (chequeId == Guid.Empty)
            throw new ArgumentException("A valid cheque identifier is required.", nameof(chequeId));

        var lifecycle = await _cheques.GetLifecycleByIdAsync(chequeId, cancellationToken)
            ?? throw new KeyNotFoundException($"Promoter cheque '{chequeId}' does not exist.");
        return await AppendLifecycleEventAsync(
            lifecycle, eventType, evidenceReference, notes, sdcLedgerEntryId, cancellationToken);
    }

    private async Task<PromoterPaymentChequeEvent> AppendLifecycleEventAsync(
        PromoterPaymentChequeLifecycleSnapshot lifecycle,
        PromoterPaymentChequeEventType eventType,
        string? evidenceReference,
        string? notes,
        Guid? sdcLedgerEntryId,
        CancellationToken cancellationToken)
    {
        var latest = lifecycle.Events.OrderBy(item => item.Sequence).LastOrDefault()
            ?? throw new InvalidDataException("The promoter cheque is missing its initial Issued event.");
        if (!PromoterPaymentChequeEvent.IsAllowedTransition(lifecycle.Status, eventType))
            throw new InvalidOperationException(
                $"The promoter cheque cannot transition from {lifecycle.Status} to {eventType}.");

        var now = DateTimeOffset.UtcNow;
        var chequeEvent = PromoterPaymentChequeEvent.Create(
            lifecycle.Cheque.Id,
            lifecycle.Cheque.TreasuryAccountId,
            checked(latest.Sequence + 1),
            eventType,
            now,
            now,
            evidenceReference,
            notes,
            sdcLedgerEntryId);
        await _cheques.AddEventAsync(chequeEvent, cancellationToken);
        return chequeEvent;
    }
}
