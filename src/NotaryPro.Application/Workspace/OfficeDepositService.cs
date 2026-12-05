using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Workspace;

public sealed class OfficeDepositService(
    IOfficeDepositRepository repository,
    IClock clock) : IOfficeDepositService
{
    private readonly IOfficeDepositRepository _repository =
        repository ?? throw new ArgumentNullException(nameof(repository));
    private readonly IClock _clock =
        clock ?? throw new ArgumentNullException(nameof(clock));

    public async Task<OfficeDeposit> RegisterDepositAsync(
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
        Guid? sourceLedgerEntryId = null)
    {
        if (accountCode is not (TreasuryAccountCode.OPN or TreasuryAccountCode.SDC))
            throw new InvalidOperationException("A deposit must belong to the OPN or SDC treasury account.");

        var accountId = await _repository.GetAccountIdAsync(accountCode, cancellationToken);
        var deposit = OfficeDeposit.Create(
            accountId, accountCode, officeFileId, depositorPartyId, rightsHolderPartyId,
            beneficiaryPartyId, originalAmount, occurredOn, reference, notes, _clock.UtcNow, sourceLedgerEntryId);
        if (accountCode == TreasuryAccountCode.SDC && sourceLedgerEntryId is null)
            throw new InvalidOperationException("A new SDC deposit must be linked to an exact posted SDC receipt before registration.");

        await _repository.AddAsync(deposit, cancellationToken);
        return deposit;
    }

    public Task<OfficeDeposit?> GetAsync(Guid depositId, CancellationToken cancellationToken = default) =>
        _repository.GetAsync(depositId, cancellationToken);

    public Task<IReadOnlyList<OfficeDeposit>> ListAsync(CancellationToken cancellationToken = default) =>
        _repository.ListAsync(cancellationToken);
}
