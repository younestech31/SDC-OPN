using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Workspace;

public interface ISdcClientSubledgerService
{
    Task<Party> CreateClientAsync(string displayName, PartyType partyType, string? notes, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Party>> ListClientsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LedgerEntry>> ListPostedSdcLedgerEntriesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SdcSourceAvailability>> ListSdcSourceAvailabilityAsync(CancellationToken cancellationToken = default);

    Task<SdcClientLedgerEntry> AllocateReceiptAsync(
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
        string? propertyUnitReference = null);

    Task<SdcClientLedgerEntry> RecordPaymentAsync(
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
        string? propertyUnitReference = null);

    Task<SdcClientLedgerEntry> CorrectEntryAsync(
        Guid originalEntryId,
        Money amount,
        DateOnly occurredOn,
        string reason,
        CancellationToken cancellationToken = default);

    Task<SdcAllocationHold> HoldReceiptAsync(
        Guid sourceLedgerEntryId,
        Money amount,
        string reason,
        CancellationToken cancellationToken = default);

    Task<SdcAllocationHoldRelease> ReleaseHoldAsync(
        Guid holdId,
        Money amount,
        string reason,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SdcAllocationHoldView>> ListAllocationHoldsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SdcClientLedgerLine>> GetClientLedgerAsync(Guid partyId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SdcClientLedgerEntry>> ListAllClientLedgerEntriesAsync(CancellationToken cancellationToken = default);
    Task<SdcClientDistributionTotals> GetDistributionTotalsAsync(CancellationToken cancellationToken = default);
}
