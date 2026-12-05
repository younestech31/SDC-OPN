using NotaryPro.Domain.Treasury;

namespace NotaryPro.Application.Abstractions;

public interface ICashMovementRepository
{
    Task AddAsync(CashMovement movement, CancellationToken cancellationToken = default);
    Task UpdateAsync(CashMovement movement, CancellationToken cancellationToken = default);
    Task<CashMovement?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CashMovement>> ListRecentAsync(int take, CancellationToken cancellationToken = default);
    Task<int> CountAsync(CancellationToken cancellationToken = default);
    Task<int> CountOnDateAsync(DateOnly date, CancellationToken cancellationToken = default);
}
