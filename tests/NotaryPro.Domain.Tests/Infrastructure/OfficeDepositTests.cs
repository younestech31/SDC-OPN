using Microsoft.Data.Sqlite;
using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class OfficeDepositTests
{
    private const string Key = "Synthetic-Only-Office-Deposits-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Deposit_StoresOriginalAmountAndIndependentRoles_WithoutPostingLedgerMovement()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var partyRepository = new SqliteSdcClientSubledgerRepository(database);

            var depositor = Party.Create("Synthetic Depositor", PartyType.Individual, null, clock.UtcNow);
            var rightsHolder = Party.Create("Synthetic Rights Holder", PartyType.Individual, null, clock.UtcNow);
            var beneficiary = Party.Create("Synthetic Beneficiary", PartyType.Organization, null, clock.UtcNow);
            await partyRepository.AddPartyAsync(depositor, CancellationToken);
            await partyRepository.AddPartyAsync(rightsHolder, CancellationToken);
            await partyRepository.AddPartyAsync(beneficiary, CancellationToken);

            var officeFile = OfficeFile.Create(
                "SYN-DEPOSIT-FILE-001", "Synthetic deposit file",
                new DateOnly(2026, 12, 2), clock.UtcNow);
            await new SqliteOfficeFileRepository(database).AddAsync(officeFile, CancellationToken);

            var opnLedger = new OpnLedgerService(new SqliteOpnLedgerRepository(database), clock);
            var sdcLedger = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var service = new OfficeDepositService(
                new SqliteOfficeDepositRepository(database), clock);

            Assert.Equal(Money.Zero, await opnLedger.GetPostedBalanceAsync(CancellationToken));
            Assert.Equal(Money.Zero, await sdcLedger.GetPostedBalanceAsync(CancellationToken));

            var deposit = await service.RegisterDepositAsync(
                TreasuryAccountCode.OPN,
                officeFile.Id,
                depositor.Id,
                rightsHolder.Id,
                beneficiary.Id,
                Money.FromDinars(325000m),
                new DateOnly(2026, 11, 28),
                "SYN-DEPOSIT-REF-001",
                "Synthetic deposit pending tax verification",
                CancellationToken);

            Assert.Equal(Money.FromDinars(325000m), deposit.OriginalAmount);
            Assert.Equal(depositor.Id, deposit.DepositorPartyId);
            Assert.Equal(rightsHolder.Id, deposit.RightsHolderPartyId);
            Assert.Equal(beneficiary.Id, deposit.BeneficiaryPartyId);
            Assert.Equal(OfficeDepositStatus.PendingTaxVerification, deposit.Status);

            Assert.Equal(Money.Zero, await opnLedger.GetPostedBalanceAsync(CancellationToken));
            Assert.Equal(Money.Zero, await sdcLedger.GetPostedBalanceAsync(CancellationToken));

            var roles = await new SqlitePartyFileRoleRepository(database)
                .ListByFileAsync(officeFile.Id, CancellationToken);
            Assert.Contains(roles, item => item.PartyId == depositor.Id && item.Role == PartyFileRoleType.Depositor);
            Assert.Contains(roles, item => item.PartyId == rightsHolder.Id && item.Role == PartyFileRoleType.RightsHolder);
            Assert.Contains(roles, item => item.PartyId == beneficiary.Id && item.Role == PartyFileRoleType.Beneficiary);

            var stored = await service.GetAsync(deposit.Id, CancellationToken);
            Assert.NotNull(stored);
            Assert.Equal(deposit.Id, stored.Id);
            Assert.Equal(deposit.OriginalAmount, stored.OriginalAmount);
            Assert.Equal(deposit.Status, stored.Status);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task SdcDeposit_RequiresExactPostedReceipt_AndPreventsReceiptReuse()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
            var partyRepository = new SqliteSdcClientSubledgerRepository(database);
            var depositor = Party.Create("Synthetic Deposit Source Depositor", PartyType.Individual, null, clock.UtcNow);
            var rightsHolder = Party.Create("Synthetic Deposit Source Rights Holder", PartyType.Individual, null, clock.UtcNow);
            await partyRepository.AddPartyAsync(depositor, CancellationToken);
            await partyRepository.AddPartyAsync(rightsHolder, CancellationToken);
            var officeFile = OfficeFile.Create(
                "SYN-DEPOSIT-SOURCE-FILE", "Synthetic source receipt file",
                new DateOnly(2026, 12, 5), clock.UtcNow);
            await new SqliteOfficeFileRepository(database).AddAsync(officeFile, CancellationToken);

            var sdcLedger = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var service = new OfficeDepositService(new SqliteOfficeDepositRepository(database), clock);
            var receipt = await sdcLedger.RegisterPendingAsync(
                LedgerDirection.Receipt,
                Money.FromDinars(325000m),
                new DateOnly(2026, 12, 5),
                "SYN-DEPOSIT-SOURCE-001",
                null,
                CancellationToken);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RegisterDepositAsync(
                    TreasuryAccountCode.SDC, officeFile.Id, depositor.Id, rightsHolder.Id, null,
                    Money.FromDinars(325000m), new DateOnly(2026, 12, 5),
                    "SYN-DEPOSIT-SOURCE-PENDING", null, CancellationToken, receipt.Id));

            await sdcLedger.PostAsync(receipt.Id, "SYN-DEPOSIT-SOURCE-EVIDENCE-001", CancellationToken);
            var postedBalance = await sdcLedger.GetPostedBalanceAsync(CancellationToken);
            var deposit = await service.RegisterDepositAsync(
                TreasuryAccountCode.SDC, officeFile.Id, depositor.Id, rightsHolder.Id, null,
                Money.FromDinars(325000m), new DateOnly(2026, 12, 5),
                "SYN-DEPOSIT-SOURCE-VALID", null, CancellationToken, receipt.Id);

            Assert.Equal(receipt.Id, deposit.SourceLedgerEntryId);
            Assert.Equal(postedBalance, await sdcLedger.GetPostedBalanceAsync(CancellationToken));

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RegisterDepositAsync(
                    TreasuryAccountCode.SDC, officeFile.Id, depositor.Id, rightsHolder.Id, null,
                    Money.FromDinars(325000m), new DateOnly(2026, 12, 5),
                    "SYN-DEPOSIT-SOURCE-REUSE", null, CancellationToken, receipt.Id));

            var wrongAmountReceipt = await sdcLedger.RegisterPendingAsync(
                LedgerDirection.Receipt,
                Money.FromDinars(300000m),
                new DateOnly(2026, 12, 5),
                "SYN-DEPOSIT-SOURCE-WRONG-AMOUNT",
                null,
                CancellationToken);
            await sdcLedger.PostAsync(wrongAmountReceipt.Id, "SYN-DEPOSIT-SOURCE-WRONG-AMOUNT-EVIDENCE", CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RegisterDepositAsync(
                    TreasuryAccountCode.SDC, officeFile.Id, depositor.Id, rightsHolder.Id, null,
                    Money.FromDinars(325000m), new DateOnly(2026, 12, 5),
                    "SYN-DEPOSIT-SOURCE-AMOUNT-MISMATCH", null, CancellationToken, wrongAmountReceipt.Id));

            var stored = await service.GetAsync(deposit.Id, CancellationToken);
            Assert.NotNull(stored);
            Assert.Equal(receipt.Id, stored.SourceLedgerEntryId);

            using var verification = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key);
            using (var unlink = verification.CreateCommand())
            {
                unlink.CommandText = "UPDATE office_deposits SET source_ledger_entry_id = NULL WHERE source_ledger_entry_id IS NOT NULL;";
                Assert.Throws<SqliteException>(() => unlink.ExecuteNonQuery());
            }

            using (var mutateReceipt = verification.CreateCommand())
            {
                mutateReceipt.CommandText = "UPDATE ledger_entries SET amount_centimes = amount_centimes + 1 WHERE id IN (SELECT source_ledger_entry_id FROM office_deposits WHERE source_ledger_entry_id IS NOT NULL);";
                Assert.Throws<SqliteException>(() => mutateReceipt.ExecuteNonQuery());
            }
            using (var linkedDepositCount = verification.CreateCommand())
            {
                linkedDepositCount.CommandText = "SELECT COUNT(*) FROM office_deposits WHERE source_ledger_entry_id IS NOT NULL;";
                Assert.Equal(1L, Convert.ToInt64(
                    linkedDepositCount.ExecuteScalar(),
                    System.Globalization.CultureInfo.InvariantCulture));
            }

            using (var mutateDepositAmount = verification.CreateCommand())
            {
                mutateDepositAmount.CommandText = """
                    UPDATE office_deposits
                    SET original_amount_centimes = original_amount_centimes + 1
                    WHERE source_ledger_entry_id IS NOT NULL;
                    """;
                Assert.Throws<SqliteException>(() => mutateDepositAmount.ExecuteNonQuery());
            }

            using (var readOriginalAmount = verification.CreateCommand())
            {
                readOriginalAmount.CommandText = """
                    SELECT original_amount_centimes
                    FROM office_deposits
                    WHERE source_ledger_entry_id IS NOT NULL;
                    """;
                Assert.Equal(
                    deposit.OriginalAmount.Centimes,
                    Convert.ToInt64(readOriginalAmount.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture));
            }

            using (var deleteReceipt = verification.CreateCommand())
            {
                deleteReceipt.CommandText = "DELETE FROM ledger_entries WHERE id IN (SELECT source_ledger_entry_id FROM office_deposits WHERE source_ledger_entry_id IS NOT NULL);";
                Assert.Throws<SqliteException>(() => deleteReceipt.ExecuteNonQuery());
            }
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task SdcDeposit_WithoutSourceReceipt_IsRejectedByServiceAndDatabase()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
            var parties = new SqliteSdcClientSubledgerRepository(database);
            var depositor = Party.Create("Synthetic Missing Source Depositor", PartyType.Individual, null, clock.UtcNow);
            var rightsHolder = Party.Create("Synthetic Missing Source Rights Holder", PartyType.Individual, null, clock.UtcNow);
            await parties.AddPartyAsync(depositor, CancellationToken);
            await parties.AddPartyAsync(rightsHolder, CancellationToken);
            var file = OfficeFile.Create(
                "SYN-MISSING-SOURCE-FILE", "Synthetic missing source file",
                new DateOnly(2026, 12, 5), clock.UtcNow);
            await new SqliteOfficeFileRepository(database).AddAsync(file, CancellationToken);

            var repository = new SqliteOfficeDepositRepository(database);
            var service = new OfficeDepositService(repository, clock);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RegisterDepositAsync(
                    TreasuryAccountCode.SDC, file.Id, depositor.Id, rightsHolder.Id, null,
                    Money.FromDinars(125000m), new DateOnly(2026, 12, 5),
                    "SYN-MISSING-SOURCE-SERVICE", null, CancellationToken));

            var accountId = await repository.GetAccountIdAsync(TreasuryAccountCode.SDC, CancellationToken);
            using var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key);
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO office_deposits (
                    id, treasury_account_id, office_file_id, depositor_party_id,
                    rights_holder_party_id, beneficiary_party_id, original_amount_centimes,
                    occurred_on, reference, notes, created_at_utc_unix_ms, status,
                    source_ledger_entry_id)
                VALUES (
                    $id, $account, $file, $depositor, $rightsHolder,
                    NULL, 12500000, '2026-12-05', 'SYN-MISSING-SOURCE-DATABASE',
                    NULL, $createdAt, 'PendingTaxVerification', NULL);
                """;
            command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString());
            command.Parameters.AddWithValue("$account", accountId.ToString());
            command.Parameters.AddWithValue("$file", file.Id.ToString());
            command.Parameters.AddWithValue("$depositor", depositor.Id.ToString());
            command.Parameters.AddWithValue("$rightsHolder", rightsHolder.Id.ToString());
            command.Parameters.AddWithValue("$createdAt", clock.UtcNow.ToUnixTimeMilliseconds());
            Assert.Throws<SqliteException>(() => command.ExecuteNonQuery());
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task Deposit_RejectsDuplicateReferencePerAccount_ButAllowsSameReferenceInOtherAccount()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var partyRepository = new SqliteSdcClientSubledgerRepository(database);
            var depositor = Party.Create("Synthetic Reused Party", PartyType.Individual, null, clock.UtcNow);
            var rightsHolder = Party.Create("Synthetic Rights Party", PartyType.Individual, null, clock.UtcNow);
            await partyRepository.AddPartyAsync(depositor, CancellationToken);
            await partyRepository.AddPartyAsync(rightsHolder, CancellationToken);
            var officeFile = OfficeFile.Create(
                "SYN-DEPOSIT-FILE-002", "Synthetic deposit file 2",
                new DateOnly(2026, 12, 2), clock.UtcNow);
            await new SqliteOfficeFileRepository(database).AddAsync(officeFile, CancellationToken);
            var service = new OfficeDepositService(
                new SqliteOfficeDepositRepository(database), clock);
            var sdcLedger = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var firstSource = await AddPostedSdcReceiptAsync(
                sdcLedger, Money.FromDinars(1000m), "SYN-DUPLICATE-REF-SOURCE-001");
            var secondSource = await AddPostedSdcReceiptAsync(
                sdcLedger, Money.FromDinars(500m), "SYN-DUPLICATE-REF-SOURCE-002");

            await service.RegisterDepositAsync(
                TreasuryAccountCode.SDC, officeFile.Id, depositor.Id, rightsHolder.Id, null,
                Money.FromDinars(1000m), new DateOnly(2026, 12, 2),
                "SYN-SHARED-REF", null, CancellationToken, firstSource);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RegisterDepositAsync(
                    TreasuryAccountCode.SDC, officeFile.Id, depositor.Id, rightsHolder.Id, null,
                    Money.FromDinars(500m), new DateOnly(2026, 12, 2),
                    "syn-shared-ref", null, CancellationToken, secondSource));

            var opnDeposit = await service.RegisterDepositAsync(
                TreasuryAccountCode.OPN, officeFile.Id, depositor.Id, rightsHolder.Id, null,
                Money.FromDinars(500m), new DateOnly(2026, 12, 2),
                "SYN-SHARED-REF", null, CancellationToken);
            Assert.Equal(OfficeDepositStatus.PendingTaxVerification, opnDeposit.Status);
            Assert.Equal(2, (await service.ListAsync(CancellationToken)).Count);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task Deposit_RejectsZeroAmountAndUnknownPartyReferences()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var partyRepository = new SqliteSdcClientSubledgerRepository(database);
            var depositor = Party.Create("Synthetic Valid Depositor", PartyType.Individual, null, clock.UtcNow);
            var rightsHolder = Party.Create("Synthetic Valid Rights Holder", PartyType.Individual, null, clock.UtcNow);
            await partyRepository.AddPartyAsync(depositor, CancellationToken);
            await partyRepository.AddPartyAsync(rightsHolder, CancellationToken);
            var officeFile = OfficeFile.Create(
                "SYN-DEPOSIT-FILE-003", "Synthetic deposit file 3",
                new DateOnly(2026, 12, 2), clock.UtcNow);
            await new SqliteOfficeFileRepository(database).AddAsync(officeFile, CancellationToken);
            var service = new OfficeDepositService(
                new SqliteOfficeDepositRepository(database), clock);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                service.RegisterDepositAsync(
                    TreasuryAccountCode.OPN, officeFile.Id, depositor.Id, rightsHolder.Id, null,
                    Money.Zero, new DateOnly(2026, 12, 2),
                    "SYN-ZERO-DEPOSIT", null, CancellationToken));

            await Assert.ThrowsAsync<KeyNotFoundException>(() =>
                service.RegisterDepositAsync(
                    TreasuryAccountCode.OPN, officeFile.Id, Guid.NewGuid(), rightsHolder.Id, null,
                    Money.FromDinars(100m), new DateOnly(2026, 12, 2),
                    "SYN-UNKNOWN-DEPOSITOR", null, CancellationToken));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    private static async Task<Guid> AddPostedSdcReceiptAsync(
        ISdcLedgerService ledger,
        Money amount,
        string reference)
    {
        var entry = await ledger.RegisterPendingAsync(
            LedgerDirection.Receipt, amount, new DateOnly(2026, 12, 2),
            reference, null, CancellationToken);
        await ledger.PostAsync(entry.Id, reference + "-EVIDENCE", CancellationToken);
        return entry.Id;
    }

    private static string NewDatabasePath() =>
        Path.Combine(Path.GetTempPath(), "ComptaOPN-OfficeDeposit-Tests", Guid.NewGuid().ToString("N"), "office.db");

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
