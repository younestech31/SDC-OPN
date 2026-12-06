using System.Text;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class EncryptedWalSecurityTests
{
    private const string Key = "SYN-wal-security-passphrase-2026";
    private const string Marker = "SYN-WAL-CONFIDENTIAL-CONTENT-987654321";

    [Fact]
    public async Task LiveWal_ContainsNoPlaintextMarkerOrPassphrase()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-wal-security-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "office.db");
        try
        {
            using (var connection = SqlCipherRuntimeGuard.CreateNewEncryptedDatabase(path, Key))
            {
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE syn_wal_marker (value TEXT NOT NULL); INSERT INTO syn_wal_marker VALUES ($value);";
                command.Parameters.AddWithValue("$value", Marker);
                await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

                var walPath = path + "-wal";
                Assert.True(File.Exists(walPath));
                await using var stream = new FileStream(walPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer, TestContext.Current.CancellationToken);
                var bytes = buffer.ToArray();
                Assert.True(bytes.Length > 32); // WAL header alone is not enough to test page content.
                Assert.DoesNotContain(Encoding.UTF8.GetBytes(Marker), bytes);
                Assert.DoesNotContain(Encoding.UTF8.GetBytes(Key), bytes);
            }

            // On close SQLite may checkpoint and delete the WAL; the main file remains encrypted.
            var databaseBytes = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
            Assert.DoesNotContain(Encoding.UTF8.GetBytes(Marker), databaseBytes);
            Assert.DoesNotContain(Encoding.UTF8.GetBytes(Key), databaseBytes);
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
