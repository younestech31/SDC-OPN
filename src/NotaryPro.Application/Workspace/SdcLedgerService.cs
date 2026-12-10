using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Workspace;

public sealed class SdcLedgerService(
    ISdcLedgerRepository repository,
    IClock clock) : ISdcLedgerService
{
    private readonly ISdcLedgerRepository _repository =
        repository ?? throw new ArgumentNullException(nameof(repository));
    private readonly IClock _clock =
        clock ?? throw new ArgumentNullException(nameof(clock));

    public async Task<LedgerEntry> RegisterPendingAsync(
        LedgerDirection direction,
        Money amount,
        DateOnly occurredOn,
        string? reference,
        string? notes,
        CancellationToken cancellationToken = default,
        PaymentMethod? paymentMethod = null)
    {
        var accountId = await _repository.GetAccountIdAsync(cancellationToken);
        var entry = LedgerEntry.CreatePending(
            accountId, direction, amount, occurredOn, reference, notes, _clock.UtcNow, paymentMethod);
        await _repository.AddAsync(entry, cancellationToken);
        return entry;
    }

    public async Task<LedgerEntry> PostAsync(
        Guid entryId,
        string evidenceReference,
        CancellationToken cancellationToken = default)
    {
        var entry = await _repository.GetByIdAsync(entryId, cancellationToken)
            ?? throw new KeyNotFoundException($"SDC ledger entry '{entryId}' does not exist.");

        entry.Post(evidenceReference, _clock.UtcNow);
        await _repository.UpdateAsync(entry, cancellationToken);
        return entry;
    }

    public Task<LedgerEntry?> GetByIdAsync(
        Guid entryId,
        CancellationToken cancellationToken = default) =>
        _repository.GetByIdAsync(entryId, cancellationToken);

    public Task<IReadOnlyList<LedgerEntry>> ListByDirectionAmountAndDateAsync(
        LedgerDirection direction,
        Money amount,
        DateOnly occurredOn,
        CancellationToken cancellationToken = default) =>
        _repository.ListByDirectionAmountAndDateAsync(direction, amount, occurredOn, cancellationToken);

    public Task<IReadOnlyList<LedgerEntry>> ListRecentAsync(
        int take,
        CancellationToken cancellationToken = default) =>
        _repository.ListRecentAsync(take, cancellationToken);

    public Task<Money> GetPostedBalanceAsync(CancellationToken cancellationToken = default) =>
        _repository.GetPostedBalanceAsync(cancellationToken);
}
