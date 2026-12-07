using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class SqliteOpnLedgerRepositoryTests
{
    private const string Key = "Synthetic-Only-OPN-Ledger-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OpnLedger_PostedReceiptsAndDisbursementsDetermineBalance()
    {
        var path = NewDatabasePath();
        var now = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);

            var repository = new SqliteOpnLedgerRepository(database);
            var service = new OpnLedgerService(repository, new FixedClock(now));

            var receipt = await service.RegisterPendingAsync(
                LedgerDirection.Receipt,
                Money.FromDinars(1250.50m),
                new DateOnly(2026, 12, 1),
                "SYN-OPN-RECEIPT-001",
                "Synthetic OPN receipt",
                CancellationToken);

            Assert.Equal(LedgerEntryStatus.PendingEvidence, receipt.Status);
            Assert.Equal(0L, (await service.GetPostedBalanceAsync(CancellationToken)).Centimes);

            var postedReceipt = await service.PostAsync(
                receipt.Id, "SYN-OPN-EVIDENCE-001", CancellationToken);
            Assert.Equal(LedgerEntryStatus.Posted, postedReceipt.Status);
            Assert.Equal("SYN-OPN-EVIDENCE-001", postedReceipt.EvidenceReference);
            Assert.Equal(125050L, (await service.GetPostedBalanceAsync(CancellationToken)).Centimes);

            var disbursement = await service.RegisterPendingAsync(
                LedgerDirection.Disbursement,
                Money.FromDinars(250.25m),
                new DateOnly(2026, 12, 2),
                "SYN-OPN-DISBURSEMENT-001",
                null,
                CancellationToken);
            await service.PostAsync(disbursement.Id, "SYN-OPN-EVIDENCE-002", CancellationToken);

            Assert.Equal(100025L, (await service.GetPostedBalanceAsync(CancellationToken)).Centimes);
            var entries = await service.ListRecentAsync(10, CancellationToken);
            Assert.Equal(2, entries.Count);
            Assert.All(entries, entry => Assert.Equal(LedgerEntryStatus.Posted, entry.Status));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task OpnRepository_CannotWriteOrReadSdcEntries_AndBalanceRemainsSeparate()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var repository = new SqliteOpnLedgerRepository(database);

            Guid sdcEntryId;
            Guid sdcAccountId;
            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            {
                var options = new DbContextOptionsBuilder<OfficeDbContext>()
                    .UseSqlite(connection)
                    .Options;
                await using var context = new OfficeDbContext(options);
                var sdc = await context.TreasuryAccounts.AsNoTracking()
                    .SingleAsync(item => item.Code == TreasuryAccountCode.SDC, CancellationToken);
                sdcAccountId = sdc.Id;
            }

            var forbiddenEntry = LedgerEntry.CreatePending(
                sdcAccountId,
                LedgerDirection.Receipt,
                Money.FromDinars(9999m),
                new DateOnly(2026, 12, 2),
                "SYN-SDC-RECEIPT-001",
                "Synthetic SDC test entry",
                DateTimeOffset.UtcNow);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                repository.AddAsync(forbiddenEntry, CancellationToken));

            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            {
                var options = new DbContextOptionsBuilder<OfficeDbContext>()
                    .UseSqlite(connection)
                    .Options;
                await using var context = new OfficeDbContext(options);

                var sdcPostedEntry = LedgerEntry.CreatePending(
                    sdcAccountId,
                    LedgerDirection.Receipt,
                    Money.FromDinars(50000m),
                    new DateOnly(2026, 12, 2),
                    "SYN-SDC-POSTED-001",
                    "Synthetic SDC-only balance",
                    DateTimeOffset.UtcNow);
                sdcPostedEntry.Post("SYN-SDC-EVIDENCE-001", DateTimeOffset.UtcNow);
                sdcEntryId = sdcPostedEntry.Id;

                context.LedgerEntries.Add(ToRecord(sdcPostedEntry));
                await context.SaveChangesAsync(CancellationToken);
            }

            Assert.Null(await repository.GetByIdAsync(sdcEntryId, CancellationToken));
            Assert.Empty(await repository.ListRecentAsync(10, CancellationToken));
            Assert.Equal(0L, (await repository.GetPostedBalanceAsync(CancellationToken)).Centimes);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public void LedgerEntry_RequiresPositiveAmountAndEvidenceBeforePosting()
    {
        var accountId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            LedgerEntry.CreatePending(
                accountId,
                LedgerDirection.Receipt,
                Money.Zero,
                new DateOnly(2026, 12, 2),
                null,
                null,
                now));

        var entry = LedgerEntry.CreatePending(
            accountId,
            LedgerDirection.Receipt,
            Money.FromDinars(10m),
            new DateOnly(2026, 12, 2),
            null,
            null,
            now);

        Assert.Throws<ArgumentException>(() => entry.Post(" ", now));
        entry.Post("SYN-EVIDENCE-001", now);
        Assert.Throws<InvalidOperationException>(() => entry.Post("SYN-EVIDENCE-002", now));
    }

    [Fact]
    public async Task ExistingVersionTwoDatabase_UpgradesToLatestAndPreservesOfficeFiles()
    {
        var path = NewDatabasePath();
        var fileId = Guid.NewGuid();
        try
        {
            using (var database = new SqliteOfficeDatabase(path, Key))
            {
                await database.InitializeAsync(CancellationToken);
                var files = new SqliteOfficeFileRepository(database);
                await files.AddAsync(
                    OfficeFile.Create(
                        "SYN-OPN-MIGRATION-001",
                        "Synthetic existing office file",
                        new DateOnly(2026, 12, 2),
                        DateTimeOffset.UtcNow),
                    CancellationToken);
                var saved = (await files.ListAsync(CancellationToken)).Single();
                fileId = saved.Id;
            }

            using (var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key))
            {
                using var downgrade = connection.CreateCommand();
                downgrade.CommandText = """
                    DROP TABLE promoter_payment_cheques;
                    DROP TABLE promoter_payment_batch_line_events;
                    DROP TABLE promoter_payment_batch_lines;
                    DROP TABLE promoter_payment_batches;
                    DROP TABLE deposit_settlement_cheque_events;
                    DROP TABLE deposit_settlement_cheques;
                    DROP TABLE deposit_settlements;
                    DROP TABLE tax_verifications;
                    DROP TABLE office_deposits;
                    DROP TABLE incoming_loan_cheque_events;
                    DROP TABLE incoming_loan_cheques;
                    DROP TABLE sdc_allocation_hold_releases;
                    DROP TABLE sdc_allocation_holds;
                    DROP TABLE sdc_client_ledger_contexts;
                    DROP TABLE party_file_roles;
                    DROP TABLE sdc_client_ledger_entries;
                    DROP TABLE parties;
                    DROP TABLE treasury_statement_lines;
                    DROP TABLE treasury_statements;
                    DROP TABLE ledger_entries;
                    DROP TABLE treasury_accounts;
                    DELETE FROM schema_migrations WHERE version > 2;
                    PRAGMA user_version = 2;
                    """;
                downgrade.ExecuteNonQuery();
            }

            using (var upgraded = new SqliteOfficeDatabase(path, Key))
            {
                await upgraded.InitializeAsync(CancellationToken);
                var files = new SqliteOfficeFileRepository(upgraded);
                var existing = await files.GetByIdAsync(fileId, CancellationToken);
                Assert.NotNull(existing);
                Assert.Equal("SYN-OPN-MIGRATION-001", existing.Reference);
            }

            using var verification = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key);
            using var version = verification.CreateCommand();
            version.CommandText = "PRAGMA user_version;";
            Assert.Equal(SqliteOfficeDatabase.CurrentSchemaVersion, Convert.ToInt32(version.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture));
            using var netLines = verification.CreateCommand();
            netLines.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'promoter_payment_batch_deposit_net_lines';";
            Assert.Equal(1L, Convert.ToInt64(netLines.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture));
            using var accounts = verification.CreateCommand();
            accounts.CommandText = "SELECT COUNT(*) FROM treasury_accounts;";
            Assert.Equal(2L, Convert.ToInt64(accounts.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture));
            using var entries = verification.CreateCommand();
            entries.CommandText = "SELECT COUNT(*) FROM office_files;";
            Assert.Equal(1L, Convert.ToInt64(entries.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    private static LedgerEntryRecord ToRecord(LedgerEntry entry) => new()
    {
        Id = entry.Id,
        TreasuryAccountId = entry.TreasuryAccountId,
        Direction = entry.Direction,
        AmountCentimes = entry.Amount.Centimes,
        OccurredOn = entry.OccurredOn,
        RecordedAtUtcUnixMs = entry.RecordedAtUtc.ToUnixTimeMilliseconds(),
        Status = entry.Status,
        Reference = entry.Reference,
        EvidenceReference = entry.EvidenceReference,
        Notes = entry.Notes,
        PostedAtUtcUnixMs = entry.PostedAtUtc?.ToUnixTimeMilliseconds()
    };

    private static string NewDatabasePath() =>
        Path.Combine(Path.GetTempPath(), "ComptaOPN-OPN-Ledger-Tests", Guid.NewGuid().ToString("N"), "office.db");

    private static void DeleteDatabaseFiles(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return;

        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var file = path + suffix;
            if (File.Exists(file))
                File.Delete(file);
        }

        Directory.Delete(directory, recursive: false);
        var parent = Path.GetDirectoryName(directory);
        if (!string.IsNullOrWhiteSpace(parent)
            && Directory.Exists(parent)
            && !Directory.EnumerateFileSystemEntries(parent).Any())
            Directory.Delete(parent);
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }
}
