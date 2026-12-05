using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Infrastructure.Persistence;

public sealed class SqliteIncomingLoanChequeRepository(
    SqliteOfficeDatabase database) : IIncomingLoanChequeRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task AddAsync(
        IncomingLoanCheque cheque,
        IncomingLoanChequeEvent receivedEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cheque);
        ArgumentNullException.ThrowIfNull(receivedEvent);
        if (receivedEvent.ChequeId != cheque.Id
            || receivedEvent.Sequence != 1
            || receivedEvent.EventType != IncomingLoanChequeEventType.Received)
            throw new InvalidOperationException("A new incoming cheque must start with its sequence-one Received event.");

        return _database.WithContextAsync(async (context, token) =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(token);

            if (!await context.Parties.AsNoTracking().AnyAsync(item => item.Id == cheque.BankPartyId, token))
                throw new KeyNotFoundException($"Bank party '{cheque.BankPartyId}' does not exist.");
            if (!await context.Parties.AsNoTracking().AnyAsync(item => item.Id == cheque.BorrowerPartyId, token))
                throw new KeyNotFoundException($"Borrower party '{cheque.BorrowerPartyId}' does not exist.");
            if (cheque.PromoterPartyId is Guid promoterId
                && !await context.Parties.AsNoTracking().AnyAsync(item => item.Id == promoterId, token))
                throw new KeyNotFoundException($"Promoter party '{promoterId}' does not exist.");
            if (!await context.OfficeFiles.AsNoTracking().AnyAsync(item => item.Id == cheque.OfficeFileId, token))
                throw new KeyNotFoundException($"Office file '{cheque.OfficeFileId}' does not exist.");

            var duplicate = await context.IncomingLoanCheques.AsNoTracking()
                .AnyAsync(item => item.BankPartyId == cheque.BankPartyId
                    && item.ChequeNumber == cheque.ChequeNumber, token);
            if (duplicate)
                throw new InvalidOperationException("This cheque number is already registered for the selected bank.");

            context.IncomingLoanCheques.Add(ToRecord(cheque));
            context.IncomingLoanChequeEvents.Add(ToRecord(receivedEvent));
            await EnsurePartyFileRoleAsync(
                context, cheque.BankPartyId, cheque.OfficeFileId,
                PartyFileRoleType.Bank, cheque.ReceivedAtUtc, token);
            await EnsurePartyFileRoleAsync(
                context, cheque.BorrowerPartyId, cheque.OfficeFileId,
                PartyFileRoleType.Client, cheque.ReceivedAtUtc, token);
            if (cheque.PromoterPartyId is Guid linkedPromoterId)
                await EnsurePartyFileRoleAsync(
                    context, linkedPromoterId, cheque.OfficeFileId,
                    PartyFileRoleType.Promoter, cheque.ReceivedAtUtc, token);
            await context.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        }, cancellationToken);
    }

    public Task AddEventAsync(
        IncomingLoanChequeEvent chequeEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chequeEvent);
        return _database.WithContextAsync(async (context, token) =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(token);

            var chequeRecord = await context.IncomingLoanCheques.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == chequeEvent.ChequeId, token);
            if (chequeRecord is null)
                throw new KeyNotFoundException($"Incoming loan cheque '{chequeEvent.ChequeId}' does not exist.");

            var events = await context.IncomingLoanChequeEvents.AsNoTracking()
                .Where(item => item.ChequeId == chequeEvent.ChequeId)
                .OrderBy(item => item.Sequence)
                .ToListAsync(token);
            if (events.Count == 0)
                throw new InvalidDataException("An incoming cheque is missing its initial Received event.");
            if (chequeEvent.Sequence != events.Count + 1)
                throw new InvalidOperationException("The incoming cheque event sequence is stale. Refresh and retry.");

            var currentStatus = IncomingLoanChequeEvent.ToStatus(events[^1].EventType);
            if (!IncomingLoanChequeEvent.IsAllowedTransition(currentStatus, chequeEvent.EventType))
                throw new InvalidOperationException(
                    $"The transition from {currentStatus} to {chequeEvent.EventType} is not allowed.");

            if (chequeEvent.EventType == IncomingLoanChequeEventType.Collected)
            {
                var accountId = await GetSdcAccountIdAsync(context, token);
                if (chequeEvent.TreasuryAccountId != accountId
                    || chequeEvent.SdcLedgerEntryId is not Guid sdcEntryId)
                    throw new InvalidOperationException("A collected cheque must link to an SDC ledger entry.");

                var source = await context.LedgerEntries.AsNoTracking()
                    .SingleOrDefaultAsync(item => item.Id == sdcEntryId
                        && item.TreasuryAccountId == accountId, token);
                if (source is null)
                    throw new KeyNotFoundException($"SDC receipt '{sdcEntryId}' does not exist.");
                if (source.Status != LedgerEntryStatus.Posted
                    || source.Direction != LedgerDirection.Receipt)
                    throw new InvalidOperationException("A cheque can be marked collected only against a posted SDC receipt.");
                if (source.AmountCentimes != chequeRecord.ChequeAmountCentimes)
                    throw new InvalidOperationException("The posted SDC receipt amount must exactly match the cheque amount.");

                var alreadyLinked = await context.IncomingLoanChequeEvents.AsNoTracking()
                    .AnyAsync(item => item.SdcLedgerEntryId == sdcEntryId, token);
                if (alreadyLinked)
                    throw new InvalidOperationException("This SDC receipt is already linked to another incoming cheque.");
            }
            else if (chequeEvent.SdcLedgerEntryId is not null || chequeEvent.TreasuryAccountId is not null)
            {
                throw new InvalidOperationException("Only a Collected event may link to an SDC receipt.");
            }

            context.IncomingLoanChequeEvents.Add(ToRecord(chequeEvent));
            await context.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        }, cancellationToken);
    }

    public Task<IncomingLoanChequeSnapshot?> GetAsync(
        Guid chequeId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.IncomingLoanCheques.AsNoTracking()
                .Include(item => item.Events)
                .SingleOrDefaultAsync(item => item.Id == chequeId, token);
            return record is null ? null : ToSnapshot(record);
        }, cancellationToken);

    public Task<IReadOnlyList<IncomingLoanChequeSnapshot>> ListAsync(
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<IncomingLoanChequeSnapshot>>(async (context, token) =>
        {
            var records = await context.IncomingLoanCheques.AsNoTracking()
                .Include(item => item.Events)
                .OrderByDescending(item => item.ReceivedAtUtcUnixMs)
                .ThenBy(item => item.ChequeNumber)
                .ToListAsync(token);
            return records.Select(ToSnapshot).ToArray();
        }, cancellationToken);

    public Task<Guid> GetSdcAccountIdAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
            await GetSdcAccountIdAsync(context, token), cancellationToken);

    private static async Task<Guid> GetSdcAccountIdAsync(
        OfficeDbContext context,
        CancellationToken cancellationToken)
    {
        var accountId = await context.TreasuryAccounts.AsNoTracking()
            .Where(account => account.Code == TreasuryAccountCode.SDC && account.IsActive)
            .Select(account => account.Id)
            .SingleOrDefaultAsync(cancellationToken);
        return accountId == Guid.Empty
            ? throw new InvalidOperationException("The SDC treasury account is missing or inactive.")
            : accountId;
    }

    private static async Task EnsurePartyFileRoleAsync(
        OfficeDbContext context,
        Guid partyId,
        Guid officeFileId,
        PartyFileRoleType role,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken)
    {
        var exists = await context.PartyFileRoles.AnyAsync(item =>
            item.PartyId == partyId
            && item.OfficeFileId == officeFileId
            && item.Role == role, cancellationToken);
        if (exists)
            return;

        context.PartyFileRoles.Add(new PartyFileRoleRecord
        {
            Id = Guid.NewGuid(),
            PartyId = partyId,
            OfficeFileId = officeFileId,
            Role = role,
            CreatedAtUtcUnixMs = createdAtUtc.ToUnixTimeMilliseconds()
        });
    }

    private static IncomingLoanChequeSnapshot ToSnapshot(IncomingLoanChequeRecord record)
    {
        var events = record.Events
            .OrderBy(item => item.Sequence)
            .Select(FromRecord)
            .ToArray();
        if (events.Length == 0)
            throw new InvalidDataException("An incoming cheque has no lifecycle events.");

        return new IncomingLoanChequeSnapshot(
            FromRecord(record),
            IncomingLoanChequeEvent.ToStatus(events[^1].EventType),
            events);
    }

    private static IncomingLoanChequeRecord ToRecord(IncomingLoanCheque cheque) => new()
    {
        Id = cheque.Id,
        BankPartyId = cheque.BankPartyId,
        ChequeNumber = cheque.ChequeNumber,
        ChequeDate = cheque.ChequeDate,
        ApprovedLoanAmountCentimes = cheque.ApprovedLoanAmount.Centimes,
        ReleasedLoanAmountCentimes = cheque.ReleasedLoanAmount.Centimes,
        ChequeAmountCentimes = cheque.ChequeAmount.Centimes,
        BorrowerPartyId = cheque.BorrowerPartyId,
        OfficeFileId = cheque.OfficeFileId,
        PromoterPartyId = cheque.PromoterPartyId,
        LoanReference = cheque.LoanReference,
        ProjectReference = cheque.ProjectReference,
        PropertyUnitReference = cheque.PropertyUnitReference,
        ReceivedAtUtcUnixMs = cheque.ReceivedAtUtc.ToUnixTimeMilliseconds()
    };

    private static IncomingLoanCheque FromRecord(IncomingLoanChequeRecord record) =>
        IncomingLoanCheque.Rehydrate(
            record.Id,
            record.BankPartyId,
            record.ChequeNumber,
            record.ChequeDate,
            Money.FromCentimes(record.ApprovedLoanAmountCentimes),
            Money.FromCentimes(record.ReleasedLoanAmountCentimes),
            Money.FromCentimes(record.ChequeAmountCentimes),
            record.BorrowerPartyId,
            record.OfficeFileId,
            record.PromoterPartyId,
            record.LoanReference,
            record.ProjectReference,
            record.PropertyUnitReference,
            DateTimeOffset.FromUnixTimeMilliseconds(record.ReceivedAtUtcUnixMs));

    private static IncomingLoanChequeEventRecord ToRecord(IncomingLoanChequeEvent chequeEvent) => new()
    {
        Id = chequeEvent.Id,
        ChequeId = chequeEvent.ChequeId,
        Sequence = chequeEvent.Sequence,
        EventType = chequeEvent.EventType,
        OccurredAtUtcUnixMs = chequeEvent.OccurredAtUtc.ToUnixTimeMilliseconds(),
        RecordedAtUtcUnixMs = chequeEvent.RecordedAtUtc.ToUnixTimeMilliseconds(),
        Reference = chequeEvent.Reference,
        Notes = chequeEvent.Notes,
        SdcLedgerEntryId = chequeEvent.SdcLedgerEntryId,
        TreasuryAccountId = chequeEvent.TreasuryAccountId
    };

    private static IncomingLoanChequeEvent FromRecord(IncomingLoanChequeEventRecord record) =>
        IncomingLoanChequeEvent.Rehydrate(
            record.Id,
            record.ChequeId,
            record.Sequence,
            record.EventType,
            DateTimeOffset.FromUnixTimeMilliseconds(record.OccurredAtUtcUnixMs),
            DateTimeOffset.FromUnixTimeMilliseconds(record.RecordedAtUtcUnixMs),
            record.Reference,
            record.Notes,
            record.SdcLedgerEntryId,
            record.TreasuryAccountId);
}
