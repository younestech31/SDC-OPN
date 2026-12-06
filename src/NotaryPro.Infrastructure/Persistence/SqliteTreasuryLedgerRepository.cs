using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>
/// Shared ledger persistence with a fixed account scope. Account-specific
/// repositories expose only one of OPN or SDC to application services.
/// </summary>
public class SqliteTreasuryLedgerRepository : ITreasuryLedgerRepository
{
    private readonly SqliteOfficeDatabase _database;
    private readonly TreasuryAccountCode _accountCode;

    public SqliteTreasuryLedgerRepository(
        SqliteOfficeDatabase database,
        TreasuryAccountCode accountCode)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        if (!Enum.IsDefined(accountCode))
            throw new ArgumentOutOfRangeException(nameof(accountCode));
        _accountCode = accountCode;
    }

    public Task<Guid> GetAccountIdAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(
            (context, token) => GetAccountIdAsync(context, token),
            cancellationToken);

    public Task AddAsync(LedgerEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return _database.WithContextAsync(async (context, token) =>
        {
            var accountId = await GetAccountIdAsync(context, token);
            if (entry.TreasuryAccountId != accountId)
                throw new InvalidOperationException($"The {_accountCode} ledger cannot accept an entry belonging to another treasury account.");
            if (entry.Status != LedgerEntryStatus.PendingEvidence)
                throw new InvalidOperationException("A new ledger entry must await evidence before posting.");

            context.LedgerEntries.Add(ToRecord(entry));
            await context.SaveChangesAsync(token);
        }, cancellationToken);
    }

    public Task UpdateAsync(LedgerEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return _database.WithContextAsync(async (context, token) =>
        {
            var accountId = await GetAccountIdAsync(context, token);
            if (entry.TreasuryAccountId != accountId)
                throw new InvalidOperationException($"The {_accountCode} ledger cannot update an entry belonging to another treasury account.");
            if (entry.Status != LedgerEntryStatus.Posted)
                throw new InvalidOperationException("Only a posted ledger entry can be saved by this operation.");

            var record = await context.LedgerEntries.SingleOrDefaultAsync(
                item => item.Id == entry.Id && item.TreasuryAccountId == accountId, token);

            if (record is null)
                throw new KeyNotFoundException($"Ledger entry '{entry.Id}' does not exist in {_accountCode}.");
            if (record.Status != LedgerEntryStatus.PendingEvidence)
                throw new InvalidOperationException("A ledger entry can only be posted once.");

            record.Status = entry.Status;
            record.EvidenceReference = entry.EvidenceReference;
            record.PostedAtUtcUnixMs = entry.PostedAtUtc?.ToUnixTimeMilliseconds();
            await context.SaveChangesAsync(token);
        }, cancellationToken);
    }

    public Task<LedgerEntry?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var accountId = await GetAccountIdAsync(context, token);
            var record = await context.LedgerEntries.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == id && item.TreasuryAccountId == accountId, token);
            return record is null ? null : FromRecord(record);
        }, cancellationToken);

    public Task<IReadOnlyList<LedgerEntry>> ListRecentAsync(
        int take,
        CancellationToken cancellationToken = default)
    {
        if (take is < 1 or > 500)
            throw new ArgumentOutOfRangeException(nameof(take));

        return _database.WithContextAsync<IReadOnlyList<LedgerEntry>>(async (context, token) =>
        {
            var accountId = await GetAccountIdAsync(context, token);
            var records = await context.LedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId)
                .OrderByDescending(item => item.OccurredOn)
                .ThenByDescending(item => item.RecordedAtUtcUnixMs)
                .ThenByDescending(item => item.Id)
                .Take(take)
                .ToListAsync(token);

            return records.Select(FromRecord).ToArray();
        }, cancellationToken);
    }

    public Task<IReadOnlyList<LedgerEntry>> ListByDirectionAmountAndDateAsync(
        LedgerDirection direction,
        Money amount,
        DateOnly occurredOn,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<LedgerEntry>>(async (context, token) =>
        {
            var accountId = await GetAccountIdAsync(context, token);
            var records = await context.LedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId
                    && item.Direction == direction
                    && item.AmountCentimes == amount.Centimes
                    && item.OccurredOn == occurredOn)
                .OrderByDescending(item => item.OccurredOn)
                .ThenByDescending(item => item.RecordedAtUtcUnixMs)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    public Task<(int Pending, int Posted)> GetStatusCountsAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var accountId = await GetAccountIdAsync(context, token);
            var counts = await context.LedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId)
                .GroupBy(item => item.Status)
                .Select(group => new { Status = group.Key, Count = group.Count() })
                .ToListAsync(token);
            return (
                counts.FirstOrDefault(item => item.Status == LedgerEntryStatus.PendingEvidence)?.Count ?? 0,
                counts.FirstOrDefault(item => item.Status == LedgerEntryStatus.Posted)?.Count ?? 0);
        }, cancellationToken);

    public Task<Money> GetPostedBalanceAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var accountId = await GetAccountIdAsync(context, token);
            var signedCentimes = await context.LedgerEntries
                .Where(item => item.TreasuryAccountId == accountId
                    && item.Status == LedgerEntryStatus.Posted)
                .Select(item => item.Direction == LedgerDirection.Receipt
                    ? item.AmountCentimes
                    : -item.AmountCentimes)
                .SumAsync(token);

            return Money.FromCentimes(signedCentimes);
        }, cancellationToken);

    private async Task<Guid> GetAccountIdAsync(
        OfficeDbContext context,
        CancellationToken cancellationToken)
    {
        var accountId = await context.TreasuryAccounts.AsNoTracking()
            .Where(item => item.Code == _accountCode && item.IsActive)
            .Select(item => item.Id)
            .SingleOrDefaultAsync(cancellationToken);

        return accountId == Guid.Empty
            ? throw new InvalidOperationException($"The {_accountCode} treasury account is missing or inactive.")
            : accountId;
    }

    private static LedgerEntryRecord ToRecord(LedgerEntry entry) => new()
    {
        Id = entry.Id,
        TreasuryAccountId = entry.TreasuryAccountId,
        Direction = entry.Direction,
        AmountCentimes = entry.Amount.Centimes,
        OccurredOn = entry.OccurredOn,
        RecordedAtUtcUnixMs = entry.RecordedAtUtc.ToUnixTimeMilliseconds(),
        Status = entry.Status,
        Reference = entry.Reference,
        EvidenceReference = entry.EvidenceReference,
        Notes = entry.Notes,
        PostedAtUtcUnixMs = entry.PostedAtUtc?.ToUnixTimeMilliseconds(),
        PaymentMethod = entry.PaymentMethod
    };

    private static LedgerEntry FromRecord(LedgerEntryRecord record) =>
        LedgerEntry.Rehydrate(
            record.Id,
            record.TreasuryAccountId,
            record.Direction,
            Money.FromCentimes(record.AmountCentimes),
            record.OccurredOn,
            DateTimeOffset.FromUnixTimeMilliseconds(record.RecordedAtUtcUnixMs),
            record.Reference,
            record.Notes,
            record.Status,
            record.EvidenceReference,
            record.PostedAtUtcUnixMs is long postedAt
                ? DateTimeOffset.FromUnixTimeMilliseconds(postedAt)
                : null,
            record.PaymentMethod);
}
