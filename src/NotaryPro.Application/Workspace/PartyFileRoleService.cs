using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Parties;

namespace NotaryPro.Application.Workspace;

public sealed class PartyFileRoleService(
    IPartyFileRoleRepository repository,
    IClock clock) : IPartyFileRoleService
{
    private readonly IPartyFileRoleRepository _repository =
        repository ?? throw new ArgumentNullException(nameof(repository));
    private readonly IClock _clock =
        clock ?? throw new ArgumentNullException(nameof(clock));

    public async Task<PartyFileRole> AddRoleAsync(
        Guid partyId,
        Guid officeFileId,
        PartyFileRoleType role,
        CancellationToken cancellationToken = default)
    {
        var relation = PartyFileRole.Create(partyId, officeFileId, role, _clock.UtcNow);
        await _repository.AddAsync(relation, cancellationToken);
        return relation;
    }

    public Task<IReadOnlyList<PartyFileRole>> ListAllAsync(CancellationToken cancellationToken = default) =>
        _repository.ListAllAsync(cancellationToken);

    public Task<IReadOnlyList<PartyFileRole>> ListByFileAsync(
        Guid officeFileId,
        CancellationToken cancellationToken = default) =>
        _repository.ListByFileAsync(officeFileId, cancellationToken);
}
