using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Infrastructure.Persistence;

public sealed class SqliteCashMovementRepository(SqliteOfficeDatabase database) : ICashMovementRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task AddAsync(CashMovement movement, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(movement);

        return _database.WithContextAsync(async (context, token) =>
        {
            context.CashMovements.Add(ToRecord(movement));
            await context.SaveChangesAsync(token);
        }, cancellationToken);
    }

    public Task UpdateAsync(CashMovement movement, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(movement);

        return _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.CashMovements.SingleOrDefaultAsync(
                item => item.Id == movement.Id, token);

            if (record is null)
                throw new KeyNotFoundException($"Cash movement '{movement.Id}' does not exist.");

            record.SettlementStatus = movement.SettlementStatus;
            record.SettlementNote = movement.SettlementNote;
            record.SettledAtUtcUnixMs = movement.SettledAtUtc?.ToUnixTimeMilliseconds();
            await context.SaveChangesAsync(token);
        }, cancellationToken);
    }

    public Task<CashMovement?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.CashMovements.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == id, token);
            return record is null ? null : FromRecord(record);
        }, cancellationToken);

    public Task<IReadOnlyList<CashMovement>> ListRecentAsync(
        int take,
        CancellationToken cancellationToken = default)
    {
        if (take is < 1 or > 500)
            throw new ArgumentOutOfRangeException(nameof(take));

        return _database.WithContextAsync<IReadOnlyList<CashMovement>>(async (context, token) =>
        {
            var records = await context.CashMovements.AsNoTracking()
                .OrderByDescending(item => item.RecordedAtUtcUnixMs)
                .Take(take)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);
    }

    public Task<int> CountAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(
            (context, token) => context.CashMovements.CountAsync(token),
            cancellationToken);

    public Task<int> CountOnDateAsync(DateOnly date, CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(
            (context, token) => context.CashMovements.CountAsync(item => item.OccurredOn == date, token),
            cancellationToken);

    private static CashMovementRecord ToRecord(CashMovement movement) => new()
    {
        Id = movement.Id,
        OfficeFileId = movement.OfficeFileId,
        Kind = movement.Kind,
        PaymentMethod = movement.PaymentMethod,
        FundPool = movement.FundPool,
        AmountCentimes = movement.Amount.Centimes,
        OccurredOn = movement.OccurredOn,
        Reference = movement.Reference,
        Notes = movement.Notes,
        RecordedAtUtcUnixMs = movement.RecordedAtUtc.ToUnixTimeMilliseconds(),
        SettlementStatus = movement.SettlementStatus,
        SettlementNote = movement.SettlementNote,
        SettledAtUtcUnixMs = movement.SettledAtUtc?.ToUnixTimeMilliseconds()
    };

    private static CashMovement FromRecord(CashMovementRecord record) =>
        CashMovement.Rehydrate(
            record.Id,
            record.OfficeFileId,
            record.Kind,
            record.PaymentMethod,
            record.FundPool,
            Money.FromCentimes(record.AmountCentimes),
            record.OccurredOn,
            record.Reference,
            record.Notes,
            DateTimeOffset.FromUnixTimeMilliseconds(record.RecordedAtUtcUnixMs),
            record.SettlementStatus,
            record.SettlementNote,
            record.SettledAtUtcUnixMs is long settledAt
                ? DateTimeOffset.FromUnixTimeMilliseconds(settledAt)
                : null);
}
