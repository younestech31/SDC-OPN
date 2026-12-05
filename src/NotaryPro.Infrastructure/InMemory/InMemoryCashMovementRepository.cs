using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;

namespace NotaryPro.Infrastructure.InMemory;

public sealed class InMemoryCashMovementRepository : ICashMovementRepository
{
    private readonly Dictionary<Guid, CashMovement> _items = [];
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task AddAsync(CashMovement movement, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(movement);
        await _gate.WaitAsync(cancellationToken);
        try { _items.Add(movement.Id, movement); }
        finally { _gate.Release(); }
    }

    public async Task UpdateAsync(CashMovement movement, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(movement);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_items.ContainsKey(movement.Id))
                throw new KeyNotFoundException($"Cash movement '{movement.Id}' does not exist.");
            _items[movement.Id] = movement;
        }
        finally { _gate.Release(); }
    }

    public async Task<CashMovement?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try { return _items.GetValueOrDefault(id); }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<CashMovement>> ListRecentAsync(int take, CancellationToken cancellationToken = default)
    {
        if (take is < 1 or > 500)
            throw new ArgumentOutOfRangeException(nameof(take));

        await _gate.WaitAsync(cancellationToken);
        try
        {
            return _items.Values.OrderByDescending(movement => movement.RecordedAtUtc).Take(take).ToArray();
        }
        finally { _gate.Release(); }
    }

    public async Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try { return _items.Count; }
        finally { _gate.Release(); }
    }

    public async Task<int> CountOnDateAsync(DateOnly date, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try { return _items.Values.Count(movement => movement.OccurredOn == date); }
        finally { _gate.Release(); }
    }
}
