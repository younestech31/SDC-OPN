namespace NotaryPro.Application.Abstractions;

/// <summary>One operational notification surfaced in the header bell.</summary>
public sealed record NotificationData(
    Guid Id,
    string Kind,
    string Severity,
    string Title,
    string Body,
    string? EntityType,
    string? EntityId,
    string DedupeKey,
    long CreatedAtUtcUnixMs,
    long? ReadAtUtcUnixMs,
    string? DueOn);

/// <summary>Stored operational notifications (schema v19).</summary>
public interface INotificationRepository
{
    Task<IReadOnlyList<NotificationData>> ListAsync(
        int take,
        bool unreadOnly,
        CancellationToken cancellationToken = default);

    Task<int> CountUnreadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Reconciles stored notifications with the currently active rule results:
    /// upserts every active item (read state is preserved), removes unread items
    /// whose condition resolved, and prunes read items older than the retention window.
    /// </summary>
    Task ReconcileAsync(
        IReadOnlyList<NotificationData> active,
        long nowUtcUnixMs,
        int keepReadDays = 30,
        CancellationToken cancellationToken = default);

    Task<bool> MarkReadAsync(Guid id, long readAtUtcUnixMs, CancellationToken cancellationToken = default);

    Task<int> MarkAllReadAsync(long readAtUtcUnixMs, CancellationToken cancellationToken = default);
}
