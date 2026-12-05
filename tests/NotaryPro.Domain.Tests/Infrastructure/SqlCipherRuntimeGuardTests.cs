using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class SqlCipherRuntimeGuardTests
{
    [Fact]
    public void VerifyProvider_ReturnsTheLoadedNativeProviderVersion()
    {
        var version = SqlCipherRuntimeGuard.VerifyProvider();
        Assert.False(string.IsNullOrWhiteSpace(version));
    }

    [Fact]
    public void CreateAndReopen_UsesSqlCipher4AndPreservesData()
    {
        var databasePath = NewDatabasePath();
        try
        {
            using (var connection = SqlCipherRuntimeGuard.CreateNewEncryptedDatabase(
                databasePath, "Test-Only-Strong-Key-2026"))
            {
                Assert.Equal("sqlcipher", ReadString(connection, "PRAGMA cipher;"));
                Assert.Equal("4", ReadString(connection, "PRAGMA legacy;"));

                Execute(connection, "CREATE TABLE sample_data (id INTEGER PRIMARY KEY, value TEXT NOT NULL);");
                using var insert = connection.CreateCommand();
                insert.CommandText = "INSERT INTO sample_data (value) VALUES ($value);";
                insert.Parameters.AddWithValue("$value", "synthetic-test-row");
                insert.ExecuteNonQuery();
            }

            Assert.True(File.Exists(databasePath));
            Assert.False(HasPlaintextSqliteHeader(databasePath));

            using var reopened = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(
                databasePath, "Test-Only-Strong-Key-2026");
            Assert.Equal("synthetic-test-row", ReadString(reopened, "SELECT value FROM sample_data WHERE id = 1;"));
        }
        finally
        {
            DeleteDatabaseFiles(databasePath);
        }
    }

    [Fact]
    public void OpenExisting_WithWrongPassphraseFailsAndLeavesFileUntouched()
    {
        var databasePath = NewDatabasePath();
        try
        {
            using (var connection = SqlCipherRuntimeGuard.CreateNewEncryptedDatabase(
                databasePath, "Correct-Test-Key-2026"))
            {
                Execute(connection, "CREATE TABLE protected_data (id INTEGER PRIMARY KEY, value TEXT NOT NULL);");
                Execute(connection, "INSERT INTO protected_data (value) VALUES ('synthetic');");
            }

            var before = SHA256.HashData(File.ReadAllBytes(databasePath));
            Assert.Throws<SqliteException>(() =>
                SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(databasePath, "Wrong-Test-Key-2026"));

            var after = SHA256.HashData(File.ReadAllBytes(databasePath));
            Assert.True(before.SequenceEqual(after));
            Assert.True(File.Exists(databasePath));
        }
        finally
        {
            DeleteDatabaseFiles(databasePath);
        }
    }

    [Fact]
    public void CreateNew_DoesNotOverwriteAnExistingDatabase()
    {
        var databasePath = NewDatabasePath();
        try
        {
            using (SqlCipherRuntimeGuard.CreateNewEncryptedDatabase(databasePath, "Test-Only-Strong-Key-2026"))
            {
            }

            Assert.Throws<IOException>(() =>
                SqlCipherRuntimeGuard.CreateNewEncryptedDatabase(databasePath, "Another-Test-Key-2026"));
        }
        finally
        {
            DeleteDatabaseFiles(databasePath);
        }
    }

    [Fact]
    public void OpenExisting_RejectsPlaintextDatabaseAndDoesNotModifyIt()
    {
        _ = SqlCipherRuntimeGuard.VerifyProvider();
        var databasePath = NewDatabasePath();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
            var plaintextHeader = Encoding.ASCII.GetBytes("SQLite format 3\0");
            File.WriteAllBytes(databasePath, plaintextHeader.Concat(new byte[64]).ToArray());

            var before = SHA256.HashData(File.ReadAllBytes(databasePath));
            Assert.Throws<InvalidDataException>(() =>
                SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(databasePath, "Test-Only-Strong-Key-2026"));
            var after = SHA256.HashData(File.ReadAllBytes(databasePath));

            Assert.True(before.SequenceEqual(after));
        }
        finally
        {
            DeleteDatabaseFiles(databasePath);
        }
    }

    private static string NewDatabasePath() =>
        Path.Combine(Path.GetTempPath(), "ComptaOPN-SqlCipher-Tests", Guid.NewGuid().ToString("N"), "office.db");

    private static bool HasPlaintextSqliteHeader(string path)
    {
        var expected = Encoding.ASCII.GetBytes("SQLite format 3\0");
        var actual = new byte[expected.Length];
        using var stream = File.OpenRead(path);
        var read = stream.Read(actual, 0, actual.Length);
        return read == actual.Length && actual.SequenceEqual(expected);
    }

    private static string ReadString(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(command.ExecuteScalar(), CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void DeleteDatabaseFiles(string databasePath)
    {
        var directory = Path.GetDirectoryName(databasePath);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return;

        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = databasePath + suffix;
            if (File.Exists(path))
                File.Delete(path);
        }

        Directory.Delete(directory, recursive: false);
        var parent = Path.GetDirectoryName(directory);
        if (!string.IsNullOrWhiteSpace(parent)
            && Directory.Exists(parent)
            && !Directory.EnumerateFileSystemEntries(parent).Any())
            Directory.Delete(parent);
    }
}
