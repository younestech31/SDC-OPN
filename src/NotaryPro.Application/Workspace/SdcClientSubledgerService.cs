using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Workspace;

public sealed class SdcClientSubledgerService(
    ISdcClientSubledgerRepository repository,
    IClock clock) : ISdcClientSubledgerService
{
    private readonly ISdcClientSubledgerRepository _repository =
        repository ?? throw new ArgumentNullException(nameof(repository));
    private readonly IClock _clock =
        clock ?? throw new ArgumentNullException(nameof(clock));

    public async Task<Party> CreateClientAsync(
        string displayName,
        PartyType partyType,
        string? notes,
        CancellationToken cancellationToken = default)
    {
        var party = Party.Create(displayName, partyType, notes, _clock.UtcNow);
        await _repository.AddPartyAsync(party, cancellationToken);
        return party;
    }

    public Task<IReadOnlyList<Party>> ListClientsAsync(CancellationToken cancellationToken = default) =>
        _repository.ListPartiesAsync(cancellationToken);

    public Task<IReadOnlyList<LedgerEntry>> ListPostedSdcLedgerEntriesAsync(CancellationToken cancellationToken = default) =>
        _repository.ListPostedSdcLedgerEntriesAsync(cancellationToken);

    public Task<IReadOnlyList<SdcSourceAvailability>> ListSdcSourceAvailabilityAsync(CancellationToken cancellationToken = default) =>
        _repository.ListSdcSourceAvailabilityAsync(cancellationToken);

    public async Task<SdcAllocationHold> HoldReceiptAsync(
        Guid sourceLedgerEntryId,
        Money amount,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var accountId = await _repository.GetSdcAccountIdAsync(cancellationToken);
        var source = await _repository.GetSdcLedgerEntryAsync(sourceLedgerEntryId, cancellationToken)
            ?? throw new KeyNotFoundException($"SDC ledger entry '{sourceLedgerEntryId}' does not exist.");
        var hold = SdcAllocationHold.Create(accountId, source, amount, reason, _clock.UtcNow);
        await _repository.AddAllocationHoldAsync(hold, cancellationToken);
        return hold;
    }

    public async Task<SdcAllocationHoldRelease> ReleaseHoldAsync(
        Guid holdId,
        Money amount,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var holds = await _repository.ListAllocationHoldsAsync(cancellationToken);
        var hold = holds.SingleOrDefault(item => item.Hold.Id == holdId)?.Hold
            ?? throw new KeyNotFoundException($"Allocation hold '{holdId}' does not exist.");
        var release = SdcAllocationHoldRelease.Create(hold, amount, reason, _clock.UtcNow);
        await _repository.AddAllocationHoldReleaseAsync(release, cancellationToken);
        return release;
    }

    public Task<IReadOnlyList<SdcAllocationHoldView>> ListAllocationHoldsAsync(CancellationToken cancellationToken = default) =>
        _repository.ListAllocationHoldsAsync(cancellationToken);

    public async Task<SdcClientLedgerEntry> AllocateReceiptAsync(
        Guid partyId,
        Guid sourceLedgerEntryId,
        Money amount,
        DateOnly occurredOn,
        string? reference,
        string? notes,
        CancellationToken cancellationToken = default,
        Guid? officeFileId = null,
        Guid? promoterPartyId = null,
        Guid? rightsHolderPartyId = null,
        string? projectReference = null,
        string? propertyUnitReference = null)
    {
        var accountId = await _repository.GetSdcAccountIdAsync(cancellationToken);
        var source = await _repository.GetSdcLedgerEntryAsync(sourceLedgerEntryId, cancellationToken)
            ?? throw new KeyNotFoundException($"SDC ledger entry '{sourceLedgerEntryId}' does not exist.");
        var entry = SdcClientLedgerEntry.CreateAllocation(
            partyId, accountId, source, amount, occurredOn, reference, notes, _clock.UtcNow,
            officeFileId, promoterPartyId, rightsHolderPartyId, projectReference, propertyUnitReference);
        await _repository.AddClientLedgerEntryAsync(entry, cancellationToken);
        return entry;
    }

    public async Task<SdcClientLedgerEntry> RecordPaymentAsync(
        Guid partyId,
        Guid sourceLedgerEntryId,
        Money amount,
        DateOnly occurredOn,
        string? reference,
        string? notes,
        CancellationToken cancellationToken = default,
        Guid? officeFileId = null,
        Guid? promoterPartyId = null,
        Guid? rightsHolderPartyId = null,
        string? projectReference = null,
        string? propertyUnitReference = null)
    {
        var accountId = await _repository.GetSdcAccountIdAsync(cancellationToken);
        var source = await _repository.GetSdcLedgerEntryAsync(sourceLedgerEntryId, cancellationToken)
            ?? throw new KeyNotFoundException($"SDC ledger entry '{sourceLedgerEntryId}' does not exist.");
        var entry = SdcClientLedgerEntry.CreatePayment(
            partyId, accountId, source, amount, occurredOn, reference, notes, _clock.UtcNow,
            officeFileId, promoterPartyId, rightsHolderPartyId, projectReference, propertyUnitReference);
        await _repository.AddClientLedgerEntryAsync(entry, cancellationToken);
        return entry;
    }

    public async Task<SdcClientLedgerEntry> CorrectEntryAsync(
        Guid originalEntryId,
        Money amount,
        DateOnly occurredOn,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var original = await _repository.GetClientLedgerEntryAsync(originalEntryId, cancellationToken)
            ?? throw new KeyNotFoundException($"Client ledger entry '{originalEntryId}' does not exist.");
        var correction = SdcClientLedgerEntry.CreateCorrection(
            original, amount, occurredOn, reason, _clock.UtcNow);
        await _repository.AddClientLedgerEntryAsync(correction, cancellationToken);
        return correction;
    }

    public async Task<IReadOnlyList<SdcClientLedgerLine>> GetClientLedgerAsync(
        Guid partyId,
        CancellationToken cancellationToken = default)
    {
        if (partyId == Guid.Empty)
            throw new ArgumentException("A client is required.", nameof(partyId));

        var entries = await _repository.ListClientLedgerEntriesAsync(partyId, cancellationToken);
        var runningBalance = Money.Zero;
        var lines = new List<SdcClientLedgerLine>(entries.Count);
        foreach (var entry in entries)
        {
            runningBalance += entry.Direction == LedgerDirection.Receipt
                ? entry.Amount
                : Money.Zero - entry.Amount;
            lines.Add(new SdcClientLedgerLine(entry, runningBalance));
        }

        return lines;
    }

    public Task<SdcClientDistributionTotals> GetDistributionTotalsAsync(CancellationToken cancellationToken = default) =>
        _repository.GetDistributionTotalsAsync(cancellationToken);

    public Task<IReadOnlyList<SdcClientLedgerEntry>> ListAllClientLedgerEntriesAsync(
        CancellationToken cancellationToken = default) =>
        _repository.ListAllClientLedgerEntriesAsync(cancellationToken);
}
