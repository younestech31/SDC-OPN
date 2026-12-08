using System.Reflection;
using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Web;

/// <summary>
/// Prevents sessionless WorkspaceVaultManager wrappers from becoming part of
/// the public assembly surface. The test assembly has InternalsVisibleTo access
/// so the legacy methods can remain covered by focused lifecycle tests.
/// </summary>
public sealed class WorkspaceVaultApiVisibilityTests
{
    [Theory]
    [InlineData(nameof(WorkspaceVaultManager.InitOrUnlockAsync))]
    [InlineData(nameof(WorkspaceVaultManager.ExecuteWithRuntimeAsync))]
    [InlineData(nameof(WorkspaceVaultManager.ExportBackupAsync))]
    [InlineData(nameof(WorkspaceVaultManager.RestoreFromBase64Async))]
    [InlineData(nameof(WorkspaceVaultManager.RekeyAsync))]
    public void SessionlessVaultWrappers_AreInternalNotPublic(string methodName)
    {
        var publicMethod = typeof(WorkspaceVaultManager).GetMethod(
            methodName,
            BindingFlags.Instance | BindingFlags.Public);
        var internalMethod = typeof(WorkspaceVaultManager).GetMethod(
            methodName,
            BindingFlags.Instance | BindingFlags.NonPublic);

        Assert.Null(publicMethod);
        Assert.NotNull(internalMethod);
    }
}
