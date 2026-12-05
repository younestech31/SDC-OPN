using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Parties;

namespace NotaryPro.Infrastructure.InMemory;

public sealed class InMemoryOfficePartyRepository : IOfficePartyRepository
{
    private readonly Dictionary<Guid, OfficeParty> _items = [];
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task AddAsync(OfficeParty party, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(party);
        await _gate.WaitAsync(cancellationToken);
        try { _items.Add(party.Id, party); }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<OfficeParty>> ListAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try { return _items.Values.OrderBy(x => x.FullName, StringComparer.CurrentCulture).ToArray(); }
        finally { _gate.Release(); }
    }
}
