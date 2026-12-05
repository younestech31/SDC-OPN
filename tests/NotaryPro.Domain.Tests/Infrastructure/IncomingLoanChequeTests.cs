using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class IncomingLoanChequeTests
{
    private const string Key = "Synthetic-Only-Incoming-Loan-Cheques-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ChequeLifecycle_RequiresPostedMatchingSdcReceiptBeforeCollected()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var partyRepository = new SqliteSdcClientSubledgerRepository(database);
            var bank = Party.Create("Synthetic Bank", PartyType.Organization, null, clock.UtcNow);
            var borrower = Party.Create("Synthetic Borrower", PartyType.Individual, null, clock.UtcNow);
            var promoter = Party.Create("Synthetic Promoter", PartyType.Organization, null, clock.UtcNow);
            await partyRepository.AddPartyAsync(bank, CancellationToken);
            await partyRepository.AddPartyAsync(borrower, CancellationToken);
            await partyRepository.AddPartyAsync(promoter, CancellationToken);

            var officeFile = OfficeFile.Create(
                "SYN-LOAN-FILE-001", "Synthetic loan file",
                new DateOnly(2026, 12, 2), clock.UtcNow);
            await new SqliteOfficeFileRepository(database).AddAsync(officeFile, CancellationToken);

            var sdc = new SdcLedgerService(new SqliteSdcLedgerRepository(database), clock);
            var service = new IncomingLoanChequeService(
                new SqliteIncomingLoanChequeRepository(database), clock);

            var cheque = await service.RegisterAsync(
                bank.Id, "SYN-CHQ-0001", new DateOnly(2026, 11, 30),
                Money.FromDinars(1000000m), Money.FromDinars(800000m), Money.FromDinars(800000m),
                borrower.Id, officeFile.Id, promoter.Id,
                "SYN-LOAN-REF-001", "SYN-PROJECT-01", "SYN-UNIT-01",
                "SYN-RECEIPT-REF-001", CancellationToken);

            Assert.Equal(Money.Zero, await sdc.GetPostedBalanceAsync(CancellationToken));
            var received = await service.GetAsync(cheque.Id, CancellationToken);
            Assert.NotNull(received);
            Assert.Equal(IncomingLoanChequeStatus.Received, received.Status);
            Assert.Single(received.Events);

            var fileRoles = await new SqlitePartyFileRoleRepository(database)
                .ListByFileAsync(officeFile.Id, CancellationToken);
            Assert.Contains(fileRoles, role => role.PartyId == bank.Id && role.Role == PartyFileRoleType.Bank);
            Assert.Contains(fileRoles, role => role.PartyId == borrower.Id && role.Role == PartyFileRoleType.Client);
            Assert.Contains(fileRoles, role => role.PartyId == promoter.Id && role.Role == PartyFileRoleType.Promoter);

            await service.RecordEventAsync(
                cheque.Id, IncomingLoanChequeEventType.Deposited,
                "SYN-BANK-DEPOSIT-001", null, null, CancellationToken);
            await service.RecordEventAsync(
                cheque.Id, IncomingLoanChequeEventType.PendingCollection,
                "SYN-PENDING-001", null, null, CancellationToken);

            var pendingSdc = await sdc.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(800000m),
                new DateOnly(2026, 12, 2), "SYN-PENDING-SDC", null, CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RecordEventAsync(
                    cheque.Id, IncomingLoanChequeEventType.Collected,
                    "SYN-COLLECTION-PENDING", null, pendingSdc.Id, CancellationToken));

            var wrongAmount = await RegisterAndPostAsync(
                sdc, Money.FromDinars(799999m), "SYN-WRONG-AMOUNT");
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RecordEventAsync(
                    cheque.Id, IncomingLoanChequeEventType.Collected,
                    "SYN-COLLECTION-WRONG-AMOUNT", null, wrongAmount.Id, CancellationToken));

            var correctReceipt = await RegisterAndPostAsync(
                sdc, Money.FromDinars(800000m), "SYN-CORRECT-SDC-CREDIT");
            await service.RecordEventAsync(
                cheque.Id, IncomingLoanChequeEventType.Collected,
                "SYN-COLLECTION-001", null, correctReceipt.Id, CancellationToken);

            var collected = await service.GetAsync(cheque.Id, CancellationToken);
            Assert.NotNull(collected);
            Assert.Equal(IncomingLoanChequeStatus.Collected, collected.Status);
            Assert.Equal(4, collected.Events.Count);
            Assert.Equal(correctReceipt.Id, collected.Events[^1].SdcLedgerEntryId);
            Assert.Equal(cheque.ChequeAmount, Money.FromDinars(800000m));

            var secondCheque = await service.RegisterAsync(
                bank.Id, "SYN-CHQ-0002", new DateOnly(2026, 11, 30),
                Money.FromDinars(1000000m), Money.FromDinars(800000m), Money.FromDinars(800000m),
                borrower.Id, officeFile.Id, promoter.Id,
                "SYN-LOAN-REF-002", "SYN-PROJECT-01", "SYN-UNIT-02",
                null, CancellationToken);
            await service.RecordEventAsync(
                secondCheque.Id, IncomingLoanChequeEventType.Deposited,
                "SYN-BANK-DEPOSIT-002", null, null, CancellationToken);
            await service.RecordEventAsync(
                secondCheque.Id, IncomingLoanChequeEventType.PendingCollection,
                null, null, null, CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RecordEventAsync(
                    secondCheque.Id, IncomingLoanChequeEventType.Collected,
                    "SYN-DUPLICATE-COLLECTION", null, correctReceipt.Id, CancellationToken));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task ChequeRegistration_ValidatesAmountsAndBankChequeNumberUniqueness()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var partyRepository = new SqliteSdcClientSubledgerRepository(database);
            var bank = Party.Create("Synthetic Bank", PartyType.Organization, null, clock.UtcNow);
            var borrower = Party.Create("Synthetic Borrower", PartyType.Individual, null, clock.UtcNow);
            await partyRepository.AddPartyAsync(bank, CancellationToken);
            await partyRepository.AddPartyAsync(borrower, CancellationToken);
            var officeFile = OfficeFile.Create(
                "SYN-LOAN-FILE-002", "Synthetic loan file 2",
                new DateOnly(2026, 12, 2), clock.UtcNow);
            await new SqliteOfficeFileRepository(database).AddAsync(officeFile, CancellationToken);
            var service = new IncomingLoanChequeService(
                new SqliteIncomingLoanChequeRepository(database), clock);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RegisterAsync(
                    bank.Id, "SYN-CHQ-INVALID", new DateOnly(2026, 11, 30),
                    Money.FromDinars(100m), Money.FromDinars(70m), Money.FromDinars(80m),
                    borrower.Id, officeFile.Id, null,
                    "SYN-LOAN-INVALID", null, null, null, CancellationToken));

            await service.RegisterAsync(
                bank.Id, "SYN-CHQ-DUP", new DateOnly(2026, 11, 30),
                Money.FromDinars(100m), Money.FromDinars(80m), Money.FromDinars(80m),
                borrower.Id, officeFile.Id, null,
                "SYN-LOAN-DUP-1", null, null, null, CancellationToken);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RegisterAsync(
                    bank.Id, "syn-chq-dup", new DateOnly(2026, 11, 30),
                    Money.FromDinars(100m), Money.FromDinars(80m), Money.FromDinars(80m),
                    borrower.Id, officeFile.Id, null,
                    "SYN-LOAN-DUP-2", null, null, null, CancellationToken));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task ReturnedCheque_CanBeRedeposited_ButRejectedAndCancelledAreTerminal()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var partyRepository = new SqliteSdcClientSubledgerRepository(database);
            var bank = Party.Create("Synthetic Bank", PartyType.Organization, null, clock.UtcNow);
            var borrower = Party.Create("Synthetic Borrower", PartyType.Individual, null, clock.UtcNow);
            await partyRepository.AddPartyAsync(bank, CancellationToken);
            await partyRepository.AddPartyAsync(borrower, CancellationToken);
            var officeFile = OfficeFile.Create(
                "SYN-LOAN-FILE-003", "Synthetic loan file 3",
                new DateOnly(2026, 12, 2), clock.UtcNow);
            await new SqliteOfficeFileRepository(database).AddAsync(officeFile, CancellationToken);
            var service = new IncomingLoanChequeService(
                new SqliteIncomingLoanChequeRepository(database), clock);

            var returned = await service.RegisterAsync(
                bank.Id, "SYN-CHQ-RETURN", new DateOnly(2026, 11, 30),
                Money.FromDinars(100m), Money.FromDinars(80m), Money.FromDinars(80m),
                borrower.Id, officeFile.Id, null,
                "SYN-LOAN-RETURN", null, null, null, CancellationToken);
            await service.RecordEventAsync(returned.Id, IncomingLoanChequeEventType.Deposited,
                "SYN-DEPOSIT-RETURN", null, null, CancellationToken);
            await service.RecordEventAsync(returned.Id, IncomingLoanChequeEventType.Returned,
                null, "Synthetic bank return reason", null, CancellationToken);
            await service.RecordEventAsync(returned.Id, IncomingLoanChequeEventType.Deposited,
                "SYN-REDEPOSIT-RETURN", null, null, CancellationToken);
            var returnedSnapshot = await service.GetAsync(returned.Id, CancellationToken);
            Assert.NotNull(returnedSnapshot);
            Assert.Equal(IncomingLoanChequeStatus.Deposited, returnedSnapshot.Status);
            Assert.Equal(4, returnedSnapshot.Events.Count);

            var rejected = await service.RegisterAsync(
                bank.Id, "SYN-CHQ-REJECT", new DateOnly(2026, 11, 30),
                Money.FromDinars(100m), Money.FromDinars(80m), Money.FromDinars(80m),
                borrower.Id, officeFile.Id, null,
                "SYN-LOAN-REJECT", null, null, null, CancellationToken);
            await service.RecordEventAsync(rejected.Id, IncomingLoanChequeEventType.Rejected,
                null, "Synthetic rejection reason", null, CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RecordEventAsync(rejected.Id, IncomingLoanChequeEventType.Deposited,
                    "SYN-INVALID-AFTER-REJECT", null, null, CancellationToken));

            var cancelled = await service.RegisterAsync(
                bank.Id, "SYN-CHQ-CANCEL", new DateOnly(2026, 11, 30),
                Money.FromDinars(100m), Money.FromDinars(80m), Money.FromDinars(80m),
                borrower.Id, officeFile.Id, null,
                "SYN-LOAN-CANCEL", null, null, null, CancellationToken);
            await service.RecordEventAsync(cancelled.Id, IncomingLoanChequeEventType.Cancelled,
                null, "Synthetic cancellation reason", null, CancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RecordEventAsync(cancelled.Id, IncomingLoanChequeEventType.Deposited,
                    "SYN-INVALID-AFTER-CANCEL", null, null, CancellationToken));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    private static async Task<LedgerEntry> RegisterAndPostAsync(
        ISdcLedgerService service,
        Money amount,
        string reference)
    {
        var entry = await service.RegisterPendingAsync(
            LedgerDirection.Receipt, amount,
            new DateOnly(2026, 12, 2), reference, null, CancellationToken);
        return await service.PostAsync(entry.Id, reference + "-EVIDENCE", CancellationToken);
    }

    private static string NewDatabasePath() =>
        Path.Combine(Path.GetTempPath(), "ComptaOPN-IncomingLoanCheque-Tests", Guid.NewGuid().ToString("N"), "office.db");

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
