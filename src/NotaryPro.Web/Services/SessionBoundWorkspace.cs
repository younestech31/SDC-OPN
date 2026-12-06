using NotaryPro.Web.Contracts;

namespace NotaryPro.Web.Services;

/// <summary>A workspace view bound to the bearer token of one HTTP request.</summary>
public sealed class SessionBoundWorkspace(WorkspaceVaultManager vault, string? bearerToken)
{
    private readonly WorkspaceVaultManager _vault = vault ?? throw new ArgumentNullException(nameof(vault));
    private readonly string? _bearerToken = bearerToken;

    public static string? ReadBearerToken(string? authorization)
    {
        const string prefix = "Bearer ";
        return authorization is not null && authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? authorization[prefix.Length..].Trim()
            : null;
    }

    public bool ValidateSessionToken() => _vault.ValidateSessionToken(_bearerToken);
    public AuthStatusResponse GetAuthStatus() => _vault.GetAuthStatus();

    public Task<T> ExecuteWithRuntimeAsync<T>(
        Func<UnlockedWorkspaceRuntime, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default) =>
        _vault.ExecuteWithRuntimeAsync(operation, cancellationToken);

    public Task<BackupExportResponse> ExportBackupAsync(CancellationToken cancellationToken = default) =>
        _vault.ExportBackupAsync(cancellationToken);
}
