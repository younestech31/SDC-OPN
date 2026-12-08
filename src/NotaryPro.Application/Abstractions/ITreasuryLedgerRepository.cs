using NotaryPro.Application.Workspace.Models;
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
    // Read-only query; workflow policies such as duplicate rejection stay above the repository.
    Task<IReadOnlyList<LedgerEntry>> ListByDirectionAmountAndDateAsync(
        LedgerDirection direction, Money amount, DateOnly occurredOn, CancellationToken cancellationToken = default);
    // Full account history, not the bounded recent-entry display window.
    Task<(int Pending, int Posted)> GetStatusCountsAsync(CancellationToken cancellationToken = default);
    Task<Money> GetPostedBalanceAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Pages through the full account history with optional reference, status,
    /// direction, date-range and exact-amount filters. This exists because the
    /// workspace snapshot window cannot reach every pending entry (FIN-R05).
    /// </summary>
    Task<TreasuryLedgerPage> QueryAsync(
        TreasuryLedgerQuery query,
        CancellationToken cancellationToken = default);
}
