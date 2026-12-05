using NotaryPro.Application.Abstractions;

namespace NotaryPro.Web.Services;

/// <summary>
/// Appends operational events to the append-only audit_log table.
/// Audit failures never propagate: logging must not break financial operations.
/// </summary>
public static class AuditLogRecorder
{
    public static async Task TryAppendAsync(
        UnlockedWorkspaceRuntime runtime,
        string action,
        string? detail = null,
        string outcome = "Success",
        int? httpStatus = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        if (string.IsNullOrWhiteSpace(action))
            return;

        try
        {
            await runtime.AuditLog.AppendAsync(
                new AuditLogEntryData(
                    Id: Guid.NewGuid(),
                    OccurredAtUtcUnixMs: runtime.Clock.UtcNow.ToUnixTimeMilliseconds(),
                    Action: action.Trim(),
                    EntityType: null,
                    EntityId: null,
                    Detail: detail,
                    Outcome: outcome == "Failure" ? "Failure" : "Success",
                    HttpStatus: httpStatus),
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Intentionally swallowed: the audit trail must never break operations.
        }
    }
}
