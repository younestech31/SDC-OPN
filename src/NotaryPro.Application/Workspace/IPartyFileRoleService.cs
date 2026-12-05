using NotaryPro.Domain.Parties;

namespace NotaryPro.Application.Workspace;

public interface IPartyFileRoleService
{
    Task<PartyFileRole> AddRoleAsync(
        Guid partyId,
        Guid officeFileId,
        PartyFileRoleType role,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PartyFileRole>> ListAllAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PartyFileRole>> ListByFileAsync(Guid officeFileId, CancellationToken cancellationToken = default);
}
