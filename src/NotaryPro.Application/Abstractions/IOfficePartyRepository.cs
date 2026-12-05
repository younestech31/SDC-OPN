using NotaryPro.Domain.Parties;

namespace NotaryPro.Application.Abstractions;

public interface IOfficePartyRepository
{
    Task AddAsync(OfficeParty party, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OfficeParty>> ListAsync(CancellationToken cancellationToken = default);
}
