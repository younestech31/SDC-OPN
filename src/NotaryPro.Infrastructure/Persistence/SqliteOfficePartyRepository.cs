using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Parties;

namespace NotaryPro.Infrastructure.Persistence;

public sealed class SqliteOfficePartyRepository(SqliteOfficeDatabase database) : IOfficePartyRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task AddAsync(OfficeParty party, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(party);

        return _database.WithContextAsync(async (context, token) =>
        {
            context.OfficeParties.Add(new OfficePartyRecord
            {
                Id = party.Id,
                OfficeFileId = party.OfficeFileId,
                FullName = party.FullName,
                Role = party.Role,
                CreatedAtUtcUnixMs = party.CreatedAtUtc.ToUnixTimeMilliseconds()
            });

            await context.SaveChangesAsync(token);
        }, cancellationToken);
    }

    public Task<IReadOnlyList<OfficeParty>> ListAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<OfficeParty>>(async (context, token) =>
        {
            var records = await context.OfficeParties.AsNoTracking()
                .OrderBy(item => item.FullName)
                .ToListAsync(token);

            return records.Select(record => OfficeParty.Rehydrate(
                record.Id,
                record.OfficeFileId,
                record.FullName,
                record.Role,
                DateTimeOffset.FromUnixTimeMilliseconds(record.CreatedAtUtcUnixMs))).ToArray();
        }, cancellationToken);
}
