using NotaryPro.Application.Exceptions;
using NotaryPro.Infrastructure.Persistence;
using NotaryPro.Web.Hosting;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class BackupExportSizeLimitTests
{
    private const string Key = "SYN-backup-export-size-limit-key-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OversizedBackup_IsRejectedBeforePublishing_AndTemporaryFileIsRemoved()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-backup-size-limit-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var databasePath = Path.Combine(root, "office.db");
        var backupPath = Path.Combine(root, "download.db.enc");

        try
        {
            using var database = new SqliteOfficeDatabase(databasePath, Key);
            await database.InitializeAsync(Ct);

            var error = await Assert.ThrowsAsync<BackupExportSizeLimitExceededException>(
                () => database.CreateEncryptedBackupAsync(backupPath, Ct, maximumSizeBytes: 1));

            Assert.True(error.ActualSizeBytes > error.MaximumSizeBytes);
            Assert.Equal(1, error.MaximumSizeBytes);
            Assert.False(File.Exists(backupPath));
            Assert.Empty(Directory.GetFiles(root, ".*.partial"));
            Assert.True(File.Exists(databasePath));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ApiMapper_UsesPayloadTooLarge_WithoutExposingPathsOrDatabaseDetails()
    {
        var error = ApiExceptionMapper.Map(new BackupExportSizeLimitExceededException(
            actualSizeBytes: 80L * 1024 * 1024,
            maximumSizeBytes: 64L * 1024 * 1024));

        Assert.Equal(413, error.StatusCode);
        Assert.Contains("64", error.Message);
        Assert.DoesNotContain("office.db", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SYN-", error.Message, StringComparison.Ordinal);
    }
}
