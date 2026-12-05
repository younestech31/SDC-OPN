namespace NotaryPro.Application.Abstractions;

/// <summary>One chronological operations audit record (append-only).</summary>
public sealed record AuditLogEntryData(
    Guid Id,
    long OccurredAtUtcUnixMs,
    string Action,
    string? EntityType,
    string? EntityId,
    string? Detail,
    string Outcome,
    int? HttpStatus);

public interface IAuditLogRepository
{
    Task AppendAsync(AuditLogEntryData entry, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AuditLogEntryData>> ListAsync(int take, CancellationToken cancellationToken = default);
}
