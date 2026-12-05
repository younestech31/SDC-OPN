using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Abstractions;

public interface ITreasuryLedgerRepository
{
    Task<Guid> GetAccountIdAsync(CancellationToken cancellationToken = default);
    Task AddAsync(LedgerEntry entry, CancellationToken cancellationToken = default);
    Task UpdateAsync(LedgerEntry entry, CancellationToken cancellationToken = default);
    Task<LedgerEntry?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LedgerEntry>> ListRecentAsync(int take, CancellationToken cancellationToken = default);
    Task<Money> GetPostedBalanceAsync(CancellationToken cancellationToken = default);
}
