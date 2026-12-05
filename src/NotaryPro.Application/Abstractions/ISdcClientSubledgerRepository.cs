using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;

namespace NotaryPro.Application.Abstractions;

public interface ISdcClientSubledgerRepository
{
    Task<Guid> GetSdcAccountIdAsync(CancellationToken cancellationToken = default);
    Task AddPartyAsync(Party party, CancellationToken cancellationToken = default);
    Task<Party?> GetPartyAsync(Guid partyId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Party>> ListPartiesAsync(CancellationToken cancellationToken = default);
    Task<LedgerEntry?> GetSdcLedgerEntryAsync(Guid ledgerEntryId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LedgerEntry>> ListPostedSdcLedgerEntriesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SdcSourceAvailability>> ListSdcSourceAvailabilityAsync(CancellationToken cancellationToken = default);
    Task AddClientLedgerEntryAsync(SdcClientLedgerEntry entry, CancellationToken cancellationToken = default);
    Task<SdcClientLedgerEntry?> GetClientLedgerEntryAsync(Guid entryId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SdcClientLedgerEntry>> ListClientLedgerEntriesAsync(Guid partyId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SdcClientLedgerEntry>> ListAllClientLedgerEntriesAsync(CancellationToken cancellationToken = default);
    Task AddAllocationHoldAsync(SdcAllocationHold hold, CancellationToken cancellationToken = default);
    Task AddAllocationHoldReleaseAsync(SdcAllocationHoldRelease release, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SdcAllocationHoldView>> ListAllocationHoldsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SdcAllocationHoldRelease>> ListAllHoldReleasesAsync(CancellationToken cancellationToken = default);
    Task<SdcClientDistributionTotals> GetDistributionTotalsAsync(CancellationToken cancellationToken = default);
}
