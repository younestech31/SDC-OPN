using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>Stored operational notifications (schema v19).</summary>
public sealed class SqliteNotificationRepository(SqliteOfficeDatabase database) : INotificationRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task<IReadOnlyList<NotificationData>> ListAsync(
        int take,
        bool unreadOnly,
        CancellationToken cancellationToken = default)
    {
        if (take is < 1 or > 500)
            throw new ArgumentOutOfRangeException(nameof(take));

        return _database.WithContextAsync<IReadOnlyList<NotificationData>>(async (context, token) =>
        {
            var query = context.Notifications.AsNoTracking().AsQueryable();
            if (unreadOnly)
                query = query.Where(item => item.ReadAtUtcUnixMs == null);

            var records = await query
                .OrderByDescending(item => item.Severity == "Critical")
                .ThenByDescending(item => item.Severity == "Warning")
                .ThenByDescending(item => item.CreatedAtUtcUnixMs)
                .ThenByDescending(item => item.Id)
                .Take(take)
                .ToListAsync(token);

            return records.Select(FromRecord).ToArray();
        }, cancellationToken);
    }

    public Task<int> CountUnreadAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(
            async (context, token) =>
                await context.Notifications.AsNoTracking()
                    .CountAsync(item => item.ReadAtUtcUnixMs == null, token),
            cancellationToken);

    public Task ReconcileAsync(
        IReadOnlyList<NotificationData> active,
        long nowUtcUnixMs,
        int keepReadDays = 30,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(active);
        if (nowUtcUnixMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(nowUtcUnixMs));
        if (keepReadDays < 1)
            throw new ArgumentOutOfRangeException(nameof(keepReadDays));

        return _database.WithContextAsync(async (context, token) =>
        {
            const string upsertSql = """
                INSERT INTO notifications
                    (id, kind, severity, title, body, entity_type, entity_id, dedupe_key,
                     created_at_utc_unix_ms, read_at_utc_unix_ms, due_on)
                VALUES
                    ({0}, {1}, {2}, {3}, {4}, {5}, {6}, {7}, {8}, NULL, {9})
                ON CONFLICT(dedupe_key) DO UPDATE SET
                    kind = excluded.kind,
                    severity = excluded.severity,
                    title = excluded.title,
                    body = excluded.body,
                    entity_type = excluded.entity_type,
                    entity_id = excluded.entity_id,
                    due_on = excluded.due_on;
                """;

            foreach (var item in active)
            {
                await context.Database.ExecuteSqlRawAsync(
                    upsertSql,
                    new object[]
                    {
                        // Pass the Guid itself so Microsoft.Data.Sqlite stores it
                        // in the same canonical TEXT form EF queries compare against.
                        item.Id,
                        item.Kind,
                        item.Severity,
                        item.Title,
                        item.Body,
                        item.EntityType,
                        item.EntityId,
                        item.DedupeKey,
                        item.CreatedAtUtcUnixMs,
                        item.DueOn
                    },
                    token);
            }

            // Drop unread notifications whose rule condition resolved.
            if (active.Count == 0)
            {
                await context.Database.ExecuteSqlRawAsync(
                    "DELETE FROM notifications WHERE read_at_utc_unix_ms IS NULL;",
                    Array.Empty<object>(),
                    token);
            }
            else
            {
                // Only positional {0},{1}… placeholders are interpolated here;
                // the actual keys travel as bound parameters below (EF1002-safe).
                var placeholders = string.Join(",", active.Select((_, index) => "{" + index + "}"));
                var sql =
                    "DELETE FROM notifications WHERE read_at_utc_unix_ms IS NULL AND dedupe_key NOT IN ("
                    + placeholders
                    + ");";
                var keys = active.Select(item => (object)item.DedupeKey).ToArray();
                await context.Database.ExecuteSqlRawAsync(sql, keys, token);
            }

            // Retention: prune read notifications older than the keep window.
            await context.Database.ExecuteSqlRawAsync(
                """
                DELETE FROM notifications
                WHERE read_at_utc_unix_ms IS NOT NULL
                  AND read_at_utc_unix_ms < {0};
                """,
                new object[] { nowUtcUnixMs - (keepReadDays * 24L * 60L * 60L * 1000L) },
                token);
        }, cancellationToken);
    }

    public Task<bool> MarkReadAsync(Guid id, long readAtUtcUnixMs, CancellationToken cancellationToken = default)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("A notification id is required.", nameof(id));
        if (readAtUtcUnixMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(readAtUtcUnixMs));

        return _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.Notifications.SingleOrDefaultAsync(
                item => item.Id == id, token);
            if (record is null)
                return false;
            if (record.ReadAtUtcUnixMs is null)
            {
                record.ReadAtUtcUnixMs = readAtUtcUnixMs;
                await context.SaveChangesAsync(token);
            }

            return true;
        }, cancellationToken);
    }

    public Task<int> MarkAllReadAsync(long readAtUtcUnixMs, CancellationToken cancellationToken = default)
    {
        if (readAtUtcUnixMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(readAtUtcUnixMs));

        return _database.WithContextAsync(async (context, token) =>
        {
            var unread = await context.Notifications
                .Where(item => item.ReadAtUtcUnixMs == null)
                .ToListAsync(token);
            foreach (var record in unread)
                record.ReadAtUtcUnixMs = readAtUtcUnixMs;
            await context.SaveChangesAsync(token);
            return unread.Count;
        }, cancellationToken);
    }

    private static NotificationData FromRecord(NotificationRecord record) => new(
        record.Id,
        record.Kind,
        record.Severity,
        record.Title,
        record.Body,
        record.EntityType,
        record.EntityId,
        record.DedupeKey,
        record.CreatedAtUtcUnixMs,
        record.ReadAtUtcUnixMs,
        record.DueOn);
}
