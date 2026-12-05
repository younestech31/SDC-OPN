using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>
/// Creates or opens a database only when the loaded SQLite3MC native provider
/// confirms SQLCipher v4-compatible mode. This is not the official Zetetic build.
/// </summary>
public static class SqlCipherRuntimeGuard
{
    private const string RequiredCipher = "sqlcipher";
    private const int RequiredLegacyCompatibility = 4;

    private static readonly Lazy<string> ProviderVersion = new(
        InitializeProvider,
        LazyThreadSafetyMode.ExecutionAndPublication);

    public static string VerifyProvider() => ProviderVersion.Value;

    private static string InitializeProvider()
    {
        SQLitePCL.Batteries_V2.Init();

        using var probe = new SqliteConnection("Data Source=:memory:;Pooling=False");
        probe.Open();

        using var command = probe.CreateCommand();
        command.CommandText = "SELECT sqlite3mc_version();";
        var version = Convert.ToString(command.ExecuteScalar(), CultureInfo.InvariantCulture);

        if (string.IsNullOrWhiteSpace(version))
        {
            throw new InvalidOperationException(
                "SQLite3MC is not available. The application refuses to create or open a database file.");
        }

        return version.Trim();
    }

    public static SqliteConnection OpenExistingEncryptedDatabase(string databasePath, string passphrase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(passphrase);
        _ = VerifyProvider();

        var fullPath = Path.GetFullPath(databasePath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("The encrypted database does not exist.", fullPath);

        RejectPlaintextOrIncompleteDatabase(fullPath);

        var connection = new SqliteConnection(
            CreateConnectionString(fullPath, passphrase, SqliteOpenMode.ReadWrite));

        try
        {
            connection.Open();
            VerifyConnection(connection);
            ConfigureConnection(connection);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Opens an encrypted backup without changing its journal mode or other persistent settings.
    /// </summary>
    public static SqliteConnection OpenExistingEncryptedDatabaseReadOnly(
        string databasePath,
        string passphrase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(passphrase);
        _ = VerifyProvider();

        var fullPath = Path.GetFullPath(databasePath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("The encrypted database does not exist.", fullPath);

        RejectPlaintextOrIncompleteDatabase(fullPath);

        var connection = new SqliteConnection(
            CreateConnectionString(fullPath, passphrase, SqliteOpenMode.ReadOnly));

        try
        {
            connection.Open();
            VerifyConnection(connection);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    public static SqliteConnection CreateNewEncryptedDatabase(string databasePath, string passphrase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(passphrase);
        _ = VerifyProvider();

        var fullPath = Path.GetFullPath(databasePath);
        if (File.Exists(fullPath))
            throw new IOException("Refusing to overwrite an existing database file.");

        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var connection = new SqliteConnection(
            CreateConnectionString(fullPath, passphrase, SqliteOpenMode.ReadWriteCreate));

        try
        {
            connection.Open();
            VerifyConnection(connection);
            ConfigureConnection(connection);
            return connection;
        }
        catch
        {
            connection.Dispose();
            DeleteDatabaseAndSidecars(fullPath);
            throw;
        }
    }

    private static string CreateConnectionString(string fullPath, string passphrase, SqliteOpenMode mode)
    {
        var uri = new UriBuilder
        {
            Scheme = Uri.UriSchemeFile,
            Path = fullPath,
            Query = "cipher=sqlcipher&legacy=4"
        }.Uri.AbsoluteUri;

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = uri,
            Mode = mode,
            Password = passphrase,
            Pooling = false,
            DefaultTimeout = 5
        };

        return builder.ToString();
    }

    private static void VerifyConnection(SqliteConnection connection)
    {
        var version = ExecuteScalarString(connection, "SELECT sqlite3mc_version();");
        if (string.IsNullOrWhiteSpace(version))
            throw new InvalidOperationException("SQLite3MC runtime identification failed.");

        var cipher = ExecuteScalarString(connection, "PRAGMA cipher;");
        if (!string.Equals(cipher, RequiredCipher, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"The active cipher is '{cipher}', but '{RequiredCipher}' is required.");

        var legacyValue = ExecuteScalarString(connection, "PRAGMA legacy;");
        if (!int.TryParse(legacyValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var legacy)
            || legacy != RequiredLegacyCompatibility)
        {
            throw new InvalidOperationException(
                $"SQLCipher compatibility level 4 is required; active value is '{legacyValue}'.");
        }

        // Force authentication of an existing encrypted database.
        using var integrityCommand = connection.CreateCommand();
        integrityCommand.CommandText = "SELECT count(*) FROM sqlite_master;";
        _ = integrityCommand.ExecuteScalar();
    }

    private static void ConfigureConnection(SqliteConnection connection)
    {
        Execute(connection, "PRAGMA foreign_keys = ON;");
        Execute(connection, "PRAGMA recursive_triggers = ON;");
        Execute(connection, "PRAGMA synchronous = FULL;");

        using var journalCommand = connection.CreateCommand();
        journalCommand.CommandText = "PRAGMA journal_mode = WAL;";
        var journalMode = Convert.ToString(journalCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
        if (!string.Equals(journalMode, "wal", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("SQLite did not enter WAL mode.");
    }

    private static void RejectPlaintextOrIncompleteDatabase(string path)
    {
        var expected = Encoding.ASCII.GetBytes("SQLite format 3\0");
        using var stream = File.OpenRead(path);
        if (stream.Length < expected.Length)
            throw new InvalidDataException("The existing database file is incomplete; it will not be replaced.");

        var actual = new byte[expected.Length];
        var read = stream.Read(actual, 0, actual.Length);
        if (read != actual.Length)
            throw new InvalidDataException("The existing database header could not be read.");

        if (actual.AsSpan().SequenceEqual(expected))
            throw new InvalidDataException(
                "The existing database has a plaintext SQLite header. Refusing to open it as an encrypted database.");
    }

    private static string ExecuteScalarString(SqliteConnection connection, string sql)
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

    private static void DeleteDatabaseAndSidecars(string databasePath)
    {
        foreach (var path in new[] { databasePath, databasePath + "-wal", databasePath + "-shm" })
            if (File.Exists(path))
                File.Delete(path);
    }
}
