using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Workspace;

public interface IIncomingLoanChequeService
{
    Task<IncomingLoanCheque> RegisterAsync(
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
        CancellationToken cancellationToken = default);

    Task<IncomingLoanChequeSnapshot?> GetAsync(Guid chequeId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<IncomingLoanChequeSnapshot>> ListAsync(CancellationToken cancellationToken = default);

    Task<IncomingLoanChequeEvent> RecordEventAsync(
        Guid chequeId,
        IncomingLoanChequeEventType eventType,
        string? reference,
        string? notes,
        Guid? sdcLedgerEntryId = null,
        CancellationToken cancellationToken = default);
}
