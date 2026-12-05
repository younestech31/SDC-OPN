using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Workspace;

public sealed class IncomingLoanChequeService(
    IIncomingLoanChequeRepository repository,
    IClock clock) : IIncomingLoanChequeService
{
    private readonly IIncomingLoanChequeRepository _repository =
        repository ?? throw new ArgumentNullException(nameof(repository));
    private readonly IClock _clock =
        clock ?? throw new ArgumentNullException(nameof(clock));

    public async Task<IncomingLoanCheque> RegisterAsync(
        Guid bankPartyId,
        string chequeNumber,
        DateOnly chequeDate,
        Money approvedLoanAmount,
        Money releasedLoanAmount,
        Money chequeAmount,
        Guid borrowerPartyId,
        Guid officeFileId,
        Guid? promoterPartyId,
        string loanReference,
        string? projectReference,
        string? propertyUnitReference,
        string? receiptReference = null,
        CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        var cheque = IncomingLoanCheque.Create(
            bankPartyId, chequeNumber, chequeDate,
            approvedLoanAmount, releasedLoanAmount, chequeAmount,
            borrowerPartyId, officeFileId, promoterPartyId,
            loanReference, projectReference, propertyUnitReference, now);
        var receivedEvent = IncomingLoanChequeEvent.Create(
            cheque.Id, 1, IncomingLoanChequeEventType.Received,
            now, now, receiptReference, null, null, null);
        await _repository.AddAsync(cheque, receivedEvent, cancellationToken);
        return cheque;
    }

    public Task<IncomingLoanChequeSnapshot?> GetAsync(
        Guid chequeId,
        CancellationToken cancellationToken = default) =>
        _repository.GetAsync(chequeId, cancellationToken);

    public Task<IReadOnlyList<IncomingLoanChequeSnapshot>> ListAsync(
        CancellationToken cancellationToken = default) =>
        _repository.ListAsync(cancellationToken);

    public async Task<IncomingLoanChequeEvent> RecordEventAsync(
        Guid chequeId,
        IncomingLoanChequeEventType eventType,
        string? reference,
        string? notes,
        Guid? sdcLedgerEntryId = null,
        CancellationToken cancellationToken = default)
    {
        var snapshot = await _repository.GetAsync(chequeId, cancellationToken)
            ?? throw new KeyNotFoundException($"Incoming loan cheque '{chequeId}' does not exist.");
        var sequence = checked(snapshot.Events.Count + 1);
        var accountId = eventType == IncomingLoanChequeEventType.Collected
            ? await _repository.GetSdcAccountIdAsync(cancellationToken)
            : (Guid?)null;

        var now = _clock.UtcNow;
        var chequeEvent = IncomingLoanChequeEvent.Create(
            chequeId, sequence, eventType, now, now,
            reference, notes, sdcLedgerEntryId, accountId);
        await _repository.AddEventAsync(chequeEvent, cancellationToken);
        return chequeEvent;
    }
}
