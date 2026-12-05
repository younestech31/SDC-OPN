using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Workspace;

public interface IOfficeDepositService
{
    Task<OfficeDeposit> RegisterDepositAsync(
        TreasuryAccountCode accountCode,
        Guid officeFileId,
        Guid depositorPartyId,
        Guid rightsHolderPartyId,
        Guid? beneficiaryPartyId,
        Money originalAmount,
        DateOnly occurredOn,
        string reference,
        string? notes,
        CancellationToken cancellationToken = default,
        Guid? sourceLedgerEntryId = null);

    Task<OfficeDeposit?> GetAsync(Guid depositId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OfficeDeposit>> ListAsync(CancellationToken cancellationToken = default);
}
