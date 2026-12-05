using NotaryPro.Domain.Parties;

namespace NotaryPro.Application.Abstractions;

public interface IPartyFileRoleRepository
{
    Task AddAsync(PartyFileRole role, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PartyFileRole>> ListAllAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PartyFileRole>> ListByFileAsync(Guid officeFileId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PartyFileRole>> ListByPartyAsync(Guid partyId, CancellationToken cancellationToken = default);
}
