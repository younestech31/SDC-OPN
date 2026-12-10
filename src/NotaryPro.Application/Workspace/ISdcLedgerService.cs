using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Workspace;

public interface ISdcLedgerService
{
    Task<LedgerEntry> RegisterPendingAsync(
        LedgerDirection direction,
        Money amount,
        DateOnly occurredOn,
        string? reference,
        string? notes,
        CancellationToken cancellationToken = default,
        PaymentMethod? paymentMethod = null);

    Task<LedgerEntry> PostAsync(
        Guid entryId,
        string evidenceReference,
        CancellationToken cancellationToken = default);

    Task<LedgerEntry?> GetByIdAsync(Guid entryId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LedgerEntry>> ListByDirectionAmountAndDateAsync(
        LedgerDirection direction,
        Money amount,
        DateOnly occurredOn,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LedgerEntry>> ListRecentAsync(
        int take,
        CancellationToken cancellationToken = default);

    Task<Money> GetPostedBalanceAsync(CancellationToken cancellationToken = default);
}
