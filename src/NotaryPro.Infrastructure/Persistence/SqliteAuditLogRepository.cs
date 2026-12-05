using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>Append-only chronological operations audit log (schema v18).</summary>
public sealed class SqliteAuditLogRepository(SqliteOfficeDatabase database) : IAuditLogRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task AppendAsync(AuditLogEntryData entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return _database.WithContextAsync(async (context, token) =>
        {
            context.AuditLogEntries.Add(new AuditLogRecord
            {
                Id = entry.Id == Guid.Empty ? Guid.NewGuid() : entry.Id,
                OccurredAtUtcUnixMs = entry.OccurredAtUtcUnixMs,
                Action = entry.Action,
                EntityType = entry.EntityType,
                EntityId = entry.EntityId,
                Detail = entry.Detail,
                Outcome = entry.Outcome,
                HttpStatus = entry.HttpStatus
            });
            await context.SaveChangesAsync(token);
        }, cancellationToken);
    }

    public Task<IReadOnlyList<AuditLogEntryData>> ListAsync(int take, CancellationToken cancellationToken = default)
    {
        if (take is < 1 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(take));

        return _database.WithContextAsync<IReadOnlyList<AuditLogEntryData>>(async (context, token) =>
        {
            var records = await context.AuditLogEntries.AsNoTracking()
                .OrderByDescending(item => item.OccurredAtUtcUnixMs)
                .ThenByDescending(item => item.Id)
                .Take(take)
                .ToListAsync(token);

            return records.Select(record => new AuditLogEntryData(
                record.Id,
                record.OccurredAtUtcUnixMs,
                record.Action,
                record.EntityType,
                record.EntityId,
                record.Detail,
                record.Outcome,
                record.HttpStatus)).ToArray();
        }, cancellationToken);
    }
}
