using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Infrastructure.Persistence;

public sealed class SqliteSdcClientSubledgerRepository(
    SqliteOfficeDatabase database) : ISdcClientSubledgerRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task<Guid> GetSdcAccountIdAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var id = await context.TreasuryAccounts.AsNoTracking()
                .Where(account => account.Code == TreasuryAccountCode.SDC && account.IsActive)
                .Select(account => account.Id)
                .SingleOrDefaultAsync(token);
            return id == Guid.Empty
                ? throw new InvalidOperationException("The SDC treasury account is missing or inactive.")
                : id;
        }, cancellationToken);

    public Task AddPartyAsync(Party party, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(party);
        return _database.WithContextAsync(async (context, token) =>
        {
            context.Parties.Add(ToRecord(party));
            await context.SaveChangesAsync(token);
        }, cancellationToken);
    }

    public Task<Party?> GetPartyAsync(Guid partyId, CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.Parties.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == partyId, token);
            return record is null ? null : FromRecord(record);
        }, cancellationToken);

    public Task<IReadOnlyList<Party>> ListPartiesAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<Party>>(async (context, token) =>
        {
            var records = await context.Parties.AsNoTracking()
                .OrderBy(item => item.DisplayName)
                .ThenBy(item => item.Id)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    public Task<LedgerEntry?> GetSdcLedgerEntryAsync(
        Guid ledgerEntryId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var accountId = await GetSdcAccountIdAsync(context, token);
            var record = await context.LedgerEntries.AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.Id == ledgerEntryId && item.TreasuryAccountId == accountId,
                    token);
            return record is null ? null : FromRecord(record);
        }, cancellationToken);

    public Task<IReadOnlyList<LedgerEntry>> ListPostedSdcLedgerEntriesAsync(
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<LedgerEntry>>(async (context, token) =>
        {
            var accountId = await GetSdcAccountIdAsync(context, token);
            var records = await context.LedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId && item.Status == LedgerEntryStatus.Posted)
                .OrderByDescending(item => item.OccurredOn)
                .ThenByDescending(item => item.RecordedAtUtcUnixMs)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    public Task<IReadOnlyList<SdcSourceAvailability>> ListSdcSourceAvailabilityAsync(
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<SdcSourceAvailability>>(async (context, token) =>
        {
            var accountId = await GetSdcAccountIdAsync(context, token);
            var sourceRecords = await context.LedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId && item.Status == LedgerEntryStatus.Posted)
                .OrderByDescending(item => item.OccurredOn)
                .ThenByDescending(item => item.RecordedAtUtcUnixMs)
                .ToListAsync(token);
            var clientRecords = await context.SdcClientLedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId)
                .ToListAsync(token);
            var holds = await context.SdcAllocationHolds.AsNoTracking().ToListAsync(token);
            var releases = await context.SdcAllocationHoldReleases.AsNoTracking().ToListAsync(token);
            var depositSourceIds = (await context.OfficeDeposits.AsNoTracking()
                    .Where(item => item.TreasuryAccountId == accountId && item.SourceLedgerEntryId != null)
                    .Select(item => item.SourceLedgerEntryId!.Value)
                    .ToListAsync(token))
                .ToHashSet();
            var clearedSettlementDisbursementIds = await context.DepositSettlementChequeEvents.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId && item.TreasuryLedgerEntryId != null)
                .Select(item => item.TreasuryLedgerEntryId!.Value)
                .ToListAsync(token);
            var clearedPromoterDisbursementIds = await context.PromoterPaymentChequeEvents.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId && item.TreasuryLedgerEntryId != null)
                .Select(item => item.TreasuryLedgerEntryId!.Value)
                .ToListAsync(token);
            var clearedChequeDisbursementIds = clearedSettlementDisbursementIds
                .Concat(clearedPromoterDisbursementIds)
                .ToHashSet();

            var results = new List<SdcSourceAvailability>(sourceRecords.Count);
            foreach (var record in sourceRecords)
            {
                var source = FromRecord(record);
                var distributedCentimes = CalculateDistributedCentimes(
                    clientRecords.Where(item => item.SourceLedgerEntryId == source.Id),
                    source.Direction);
                var heldCentimes = source.Direction == LedgerDirection.Receipt
                    ? CalculateActiveHeldCentimes(holds, releases, source.Id)
                    : 0L;
                if (source.Direction == LedgerDirection.Receipt && depositSourceIds.Contains(source.Id))
                {
                    var depositReserved = Math.Max(0L, checked(source.Amount.Centimes - distributedCentimes - heldCentimes));
                    heldCentimes = checked(heldCentimes + depositReserved);
                }
                else if (source.Direction == LedgerDirection.Disbursement && clearedChequeDisbursementIds.Contains(source.Id))
                {
                    heldCentimes = Math.Max(0L, checked(source.Amount.Centimes - distributedCentimes));
                }

                var availableCentimes = checked(source.Amount.Centimes - distributedCentimes - heldCentimes);
                if (distributedCentimes < 0 || heldCentimes < 0 || availableCentimes < 0)
                    throw new InvalidDataException("SDC source distribution or hold totals exceed the posted source amount.");

                results.Add(new SdcSourceAvailability(
                    source,
                    Money.FromCentimes(distributedCentimes),
                    Money.FromCentimes(heldCentimes),
                    Money.FromCentimes(availableCentimes)));
            }

            return results;
        }, cancellationToken);

    public Task AddAllocationHoldAsync(
        SdcAllocationHold hold,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(hold);
        return _database.WithContextAsync(async (context, token) =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(token);
            var accountId = await GetSdcAccountIdAsync(context, token);
            if (hold.TreasuryAccountId != accountId)
                throw new InvalidOperationException("Only the SDC account can contain allocation holds.");

            var sourceRecord = await context.LedgerEntries.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == hold.SourceLedgerEntryId
                    && item.TreasuryAccountId == accountId, token);
            if (sourceRecord is null)
                throw new KeyNotFoundException($"SDC source entry '{hold.SourceLedgerEntryId}' does not exist.");
            var source = FromRecord(sourceRecord);
            if (source.Status != LedgerEntryStatus.Posted || source.Direction != LedgerDirection.Receipt)
                throw new InvalidOperationException("Only posted SDC receipts can be held.");

            var linkedToDeposit = await context.OfficeDeposits.AsNoTracking()
                .AnyAsync(item => item.SourceLedgerEntryId == source.Id, token);
            if (linkedToDeposit)
                throw new InvalidOperationException("This posted SDC receipt is already linked as an office deposit source and cannot be held for allocation.");

            var duplicateHold = await context.SdcAllocationHolds.AsNoTracking()
                .AnyAsync(item => item.SourceLedgerEntryId == source.Id
                    && item.AmountCentimes == hold.Amount.Centimes
                    && item.Reason == hold.Reason
                    && item.CreatedAtUtcUnixMs == hold.CreatedAtUtc.ToUnixTimeMilliseconds(), token);
            if (duplicateHold)
                throw new InvalidOperationException("An identical hold already exists for this source movement.");

            var clientEntries = await context.SdcClientLedgerEntries.AsNoTracking()
                .Where(item => item.SourceLedgerEntryId == source.Id)
                .ToListAsync(token);
            var holds = await context.SdcAllocationHolds.AsNoTracking()
                .Where(item => item.SourceLedgerEntryId == source.Id)
                .ToListAsync(token);
            var holdIds = holds.Select(item => item.Id).ToArray();
            var releases = holdIds.Length == 0
                ? []
                : await context.SdcAllocationHoldReleases.AsNoTracking()
                    .Where(item => holdIds.Contains(item.HoldId))
                    .ToListAsync(token);

            var distributed = CalculateDistributedCentimes(clientEntries, LedgerDirection.Receipt);
            var held = CalculateActiveHeldCentimes(holds, releases, source.Id);
            var remaining = checked(source.Amount.Centimes - distributed - held);
            if (hold.Amount.Centimes > remaining)
                throw new InvalidOperationException(
                    $"The requested hold exceeds the currently available amount ({Money.FromCentimes(Math.Max(0, remaining))} DZD).");

            context.SdcAllocationHolds.Add(ToRecord(hold));
            await context.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        }, cancellationToken);
    }

    public Task AddAllocationHoldReleaseAsync(
        SdcAllocationHoldRelease release,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(release);
        return _database.WithContextAsync(async (context, token) =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(token);
            var holdRecord = await context.SdcAllocationHolds.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == release.HoldId, token);
            if (holdRecord is null)
                throw new KeyNotFoundException($"Allocation hold '{release.HoldId}' does not exist.");

            var accountId = await GetSdcAccountIdAsync(context, token);
            if (holdRecord.TreasuryAccountId != accountId)
                throw new InvalidOperationException("Only SDC allocation holds can be released here.");

            var duplicateRelease = await context.SdcAllocationHoldReleases.AsNoTracking()
                .AnyAsync(item => item.HoldId == release.HoldId
                    && item.AmountCentimes == release.Amount.Centimes
                    && item.Reason == release.Reason
                    && item.ReleasedAtUtcUnixMs == release.ReleasedAtUtc.ToUnixTimeMilliseconds(), token);
            if (duplicateRelease)
                throw new InvalidOperationException("An identical hold release already exists.");

            var releasedCentimes = await context.SdcAllocationHoldReleases.AsNoTracking()
                .Where(item => item.HoldId == release.HoldId)
                .Select(item => item.AmountCentimes)
                .SumAsync(token);
            var remainingCentimes = checked(holdRecord.AmountCentimes - releasedCentimes);
            if (release.Amount.Centimes > remainingCentimes)
                throw new InvalidOperationException("The release exceeds the amount still held.");

            context.SdcAllocationHoldReleases.Add(ToRecord(release));
            await context.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        }, cancellationToken);
    }

    public Task<IReadOnlyList<SdcAllocationHoldView>> ListAllocationHoldsAsync(
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<SdcAllocationHoldView>>(async (context, token) =>
        {
            var accountId = await GetSdcAccountIdAsync(context, token);
            var records = await context.SdcAllocationHolds.AsNoTracking()
                .Include(item => item.Releases)
                .Where(item => item.TreasuryAccountId == accountId)
                .OrderByDescending(item => item.CreatedAtUtcUnixMs)
                .ToListAsync(token);

            return records.Select(record =>
            {
                var hold = FromRecord(record);
                var releasedCentimes = record.Releases.Aggregate(
                    0L, (total, item) => checked(total + item.AmountCentimes));
                var remainingCentimes = checked(record.AmountCentimes - releasedCentimes);
                if (remainingCentimes < 0)
                    throw new InvalidDataException("Allocation hold releases exceed the original held amount.");
                return new SdcAllocationHoldView(
                    hold,
                    Money.FromCentimes(releasedCentimes),
                    Money.FromCentimes(remainingCentimes));
            }).ToArray();
        }, cancellationToken);

    public Task<IReadOnlyList<SdcAllocationHoldRelease>> ListAllHoldReleasesAsync(
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<SdcAllocationHoldRelease>>(async (context, token) =>
        {
            var records = await context.SdcAllocationHoldReleases.AsNoTracking()
                .OrderBy(item => item.ReleasedAtUtcUnixMs)
                .ThenBy(item => item.Id)
                .ToListAsync(token);

            return records.Select(record => SdcAllocationHoldRelease.Rehydrate(
                record.Id,
                record.HoldId,
                Money.FromCentimes(record.AmountCentimes),
                record.Reason,
                DateTimeOffset.FromUnixTimeMilliseconds(record.ReleasedAtUtcUnixMs))).ToArray();
        }, cancellationToken);

    public Task AddClientLedgerEntryAsync(
        SdcClientLedgerEntry entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return _database.WithContextAsync(async (context, token) =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(token);

            var accountId = await GetSdcAccountIdAsync(context, token);
            if (entry.TreasuryAccountId != accountId)
                throw new InvalidOperationException("The client subledger accepts SDC entries only.");

            var partyExists = await context.Parties.AsNoTracking()
                .AnyAsync(item => item.Id == entry.PartyId, token);
            if (!partyExists)
                throw new KeyNotFoundException($"Party '{entry.PartyId}' does not exist.");

            var sourceRecord = await context.LedgerEntries.AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.Id == entry.SourceLedgerEntryId
                        && item.TreasuryAccountId == accountId,
                    token);
            if (sourceRecord is null)
                throw new KeyNotFoundException($"The source SDC ledger entry '{entry.SourceLedgerEntryId}' does not exist.");

            var source = FromRecord(sourceRecord);
            if (source.Status != LedgerEntryStatus.Posted)
                throw new InvalidOperationException("Only posted SDC movements can be distributed.");

            await ValidateFinancialContextAsync(context, entry, token);

            if (entry.EntryType == SdcClientLedgerEntryType.Correction)
            {
                await ValidateCorrectionAsync(context, entry, source, token);
            }
            else
            {
                var expectedDirection = entry.EntryType == SdcClientLedgerEntryType.Allocation
                    ? LedgerDirection.Receipt
                    : LedgerDirection.Disbursement;

                if (entry.Direction != expectedDirection || source.Direction != expectedDirection)
                    throw new InvalidOperationException("The client ledger event type does not match the source SDC movement direction.");

                if (entry.EntryType == SdcClientLedgerEntryType.Payment)
                {
                    var linkedToSettlementCheque = await context.DepositSettlementChequeEvents.AsNoTracking()
                        .AnyAsync(item => item.TreasuryLedgerEntryId == source.Id, token);
                    var linkedToPromoterCheque = await context.PromoterPaymentChequeEvents.AsNoTracking()
                        .AnyAsync(item => item.TreasuryLedgerEntryId == source.Id, token);
                    if (linkedToSettlementCheque || linkedToPromoterCheque)
                        throw new InvalidOperationException("This posted SDC disbursement is already linked to a cleared cheque and cannot be reused for a client payment.");
                }

                var duplicate = await context.SdcClientLedgerEntries.AsNoTracking()
                    .AnyAsync(item =>
                        item.SourceLedgerEntryId == source.Id
                        && item.PartyId == entry.PartyId
                        && item.EntryType == entry.EntryType
                        && item.AmountCentimes == entry.Amount.Centimes
                        && item.OccurredOn == entry.OccurredOn
                        && item.Reference == entry.Reference
                        && item.Notes == entry.Notes,
                        token);
                if (duplicate)
                    throw new InvalidOperationException("An identical client allocation/payment already exists for this source movement.");

                var sourceEvents = await context.SdcClientLedgerEntries.AsNoTracking()
                    .Where(item => item.SourceLedgerEntryId == source.Id)
                    .ToListAsync(token);

                var distributedCentimes = CalculateDistributedCentimes(sourceEvents, source.Direction);
                var heldCentimes = source.Direction == LedgerDirection.Receipt
                    ? await GetActiveHeldCentimesAsync(context, source.Id, token)
                    : 0L;

                var remainingCentimes = checked(source.Amount.Centimes - distributedCentimes - heldCentimes);
                if (entry.Amount.Centimes > remainingCentimes)
                    throw new InvalidOperationException(
                        $"The requested amount exceeds the remaining undistributed source amount ({Money.FromCentimes(remainingCentimes)} DZD).");
            }

            context.SdcClientLedgerEntries.Add(ToRecord(entry));
            if (HasFinancialContext(entry))
                context.SdcClientLedgerContexts.Add(ToContextRecord(entry));

            if (entry.OfficeFileId is Guid fileId)
            {
                await EnsurePartyFileRoleAsync(context, entry.PartyId, fileId, PartyFileRoleType.Client, entry.RecordedAtUtc, token);
                if (entry.PromoterPartyId is Guid promoterId)
                    await EnsurePartyFileRoleAsync(context, promoterId, fileId, PartyFileRoleType.Promoter, entry.RecordedAtUtc, token);
                if (entry.RightsHolderPartyId is Guid rightsHolderId)
                    await EnsurePartyFileRoleAsync(context, rightsHolderId, fileId, PartyFileRoleType.RightsHolder, entry.RecordedAtUtc, token);
            }

            try
            {
                await context.SaveChangesAsync(token);
            }
            catch (DbUpdateException exception)
                when (exception.InnerException?.Message.Contains("deposit source", StringComparison.OrdinalIgnoreCase) == true
                    || exception.InnerException?.Message.Contains("cleared cheque", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new InvalidOperationException(exception.InnerException.Message, exception);
            }

            await transaction.CommitAsync(token);
        }, cancellationToken);
    }

    public Task<SdcClientLedgerEntry?> GetClientLedgerEntryAsync(
        Guid entryId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.SdcClientLedgerEntries.AsNoTracking()
                .Include(item => item.Context)
                .SingleOrDefaultAsync(item => item.Id == entryId, token);
            return record is null ? null : FromRecord(record);
        }, cancellationToken);

    public Task<IReadOnlyList<SdcClientLedgerEntry>> ListClientLedgerEntriesAsync(
        Guid partyId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<SdcClientLedgerEntry>>(async (context, token) =>
        {
            var records = await context.SdcClientLedgerEntries.AsNoTracking()
                .Include(item => item.Context)
                .Where(item => item.PartyId == partyId)
                .OrderBy(item => item.OccurredOn)
                .ThenBy(item => item.RecordedAtUtcUnixMs)
                .ThenBy(item => item.Id)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    public Task<IReadOnlyList<SdcClientLedgerEntry>> ListAllClientLedgerEntriesAsync(
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<SdcClientLedgerEntry>>(async (context, token) =>
        {
            var accountId = await GetSdcAccountIdAsync(context, token);
            var records = await context.SdcClientLedgerEntries.AsNoTracking()
                .Include(item => item.Context)
                .Where(item => item.TreasuryAccountId == accountId)
                .OrderByDescending(item => item.OccurredOn)
                .ThenByDescending(item => item.RecordedAtUtcUnixMs)
                .ThenBy(item => item.Id)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    public Task<SdcClientDistributionTotals> GetDistributionTotalsAsync(
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var accountId = await GetSdcAccountIdAsync(context, token);
            var postedEntries = await context.LedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId && item.Status == LedgerEntryStatus.Posted)
                .Select(item => new { item.Direction, item.AmountCentimes })
                .ToListAsync(token);

            var clientEntries = await context.SdcClientLedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId)
                .ToListAsync(token);

            var originals = clientEntries.ToDictionary(item => item.Id);
            var holdRecords = await context.SdcAllocationHolds.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId)
                .ToListAsync(token);
            var holdIds = holdRecords.Select(item => item.Id).ToArray();
            var holdReleases = holdIds.Length == 0
                ? []
                : await context.SdcAllocationHoldReleases.AsNoTracking()
                    .Where(item => holdIds.Contains(item.HoldId))
                    .ToListAsync(token);
            long allocationCentimes = 0;
            long paymentCentimes = 0;
            long allocationCorrectionsCentimes = 0;
            long paymentCorrectionsCentimes = 0;

            foreach (var item in clientEntries)
            {
                switch (item.EntryType)
                {
                    case SdcClientLedgerEntryType.Allocation:
                        allocationCentimes = checked(allocationCentimes + item.AmountCentimes);
                        break;
                    case SdcClientLedgerEntryType.Payment:
                        paymentCentimes = checked(paymentCentimes + item.AmountCentimes);
                        break;
                    case SdcClientLedgerEntryType.Correction:
                        if (item.ReversesEntryId is not Guid originalId || !originals.TryGetValue(originalId, out var original))
                            throw new InvalidDataException("A client ledger correction refers to a missing original entry.");
                        if (original.EntryType == SdcClientLedgerEntryType.Allocation)
                            allocationCorrectionsCentimes = checked(allocationCorrectionsCentimes + item.AmountCentimes);
                        else if (original.EntryType == SdcClientLedgerEntryType.Payment)
                            paymentCorrectionsCentimes = checked(paymentCorrectionsCentimes + item.AmountCentimes);
                        else
                            throw new InvalidDataException("A client ledger correction cannot reverse another correction.");
                        break;
                    default:
                        throw new InvalidDataException("An unknown client ledger entry type was found.");
                }
            }

            var postedReceiptsCentimes = postedEntries
                .Where(item => item.Direction == LedgerDirection.Receipt)
                .Aggregate(0L, (total, item) => checked(total + item.AmountCentimes));
            var postedDisbursementsCentimes = postedEntries
                .Where(item => item.Direction == LedgerDirection.Disbursement)
                .Aggregate(0L, (total, item) => checked(total + item.AmountCentimes));
            var distributedReceiptsCentimes = checked(allocationCentimes - allocationCorrectionsCentimes);
            var distributedDisbursementsCentimes = checked(paymentCentimes - paymentCorrectionsCentimes);
            var unallocatedReceiptsCentimes = checked(postedReceiptsCentimes - distributedReceiptsCentimes);
            var unallocatedDisbursementsCentimes = checked(postedDisbursementsCentimes - distributedDisbursementsCentimes);
            var heldReceiptsCentimes = CalculateActiveHeldCentimes(holdRecords, holdReleases, sourceLedgerEntryId: null);
            var availableUnallocatedReceiptsCentimes = checked(unallocatedReceiptsCentimes - heldReceiptsCentimes);

            if (unallocatedReceiptsCentimes < 0 || unallocatedDisbursementsCentimes < 0
                || heldReceiptsCentimes < 0 || availableUnallocatedReceiptsCentimes < 0)
                throw new InvalidDataException("The distributed or held SDC total exceeds the posted treasury ledger.");

            return new SdcClientDistributionTotals(
                Money.FromCentimes(postedReceiptsCentimes),
                Money.FromCentimes(distributedReceiptsCentimes),
                Money.FromCentimes(unallocatedReceiptsCentimes),
                Money.FromCentimes(heldReceiptsCentimes),
                Money.FromCentimes(availableUnallocatedReceiptsCentimes),
                Money.FromCentimes(postedDisbursementsCentimes),
                Money.FromCentimes(distributedDisbursementsCentimes),
                Money.FromCentimes(unallocatedDisbursementsCentimes),
                Money.FromCentimes(checked(distributedReceiptsCentimes - distributedDisbursementsCentimes)));
        }, cancellationToken);

    private static long CalculateDistributedCentimes(
        IEnumerable<SdcClientLedgerEntryRecord> entries,
        LedgerDirection sourceDirection) =>
        entries.Aggregate(
            0L,
            (total, item) => checked(total + (
                item.Direction == sourceDirection
                    ? item.AmountCentimes
                    : -item.AmountCentimes)));

    private static long CalculateActiveHeldCentimes(
        IEnumerable<SdcAllocationHoldRecord> holds,
        IEnumerable<SdcAllocationHoldReleaseRecord> releases,
        Guid? sourceLedgerEntryId)
    {
        var relevantHolds = sourceLedgerEntryId is Guid sourceId
            ? holds.Where(item => item.SourceLedgerEntryId == sourceId).ToArray()
            : holds.ToArray();
        var releaseTotals = releases
            .GroupBy(item => item.HoldId)
            .ToDictionary(
                group => group.Key,
                group => group.Aggregate(0L, (total, item) => checked(total + item.AmountCentimes)));

        return relevantHolds.Aggregate(0L, (total, hold) =>
        {
            releaseTotals.TryGetValue(hold.Id, out var released);
            var remaining = checked(hold.AmountCentimes - released);
            if (remaining < 0)
                throw new InvalidDataException("Allocation hold releases exceed the held amount.");
            return checked(total + remaining);
        });
    }

    private static async Task<long> GetActiveHeldCentimesAsync(
        OfficeDbContext context,
        Guid sourceLedgerEntryId,
        CancellationToken cancellationToken)
    {
        var holds = await context.SdcAllocationHolds.AsNoTracking()
            .Where(item => item.SourceLedgerEntryId == sourceLedgerEntryId)
            .ToListAsync(cancellationToken);
        var holdIds = holds.Select(item => item.Id).ToArray();
        var releases = holdIds.Length == 0
            ? []
            : await context.SdcAllocationHoldReleases.AsNoTracking()
                .Where(item => holdIds.Contains(item.HoldId))
                .ToListAsync(cancellationToken);
        return CalculateActiveHeldCentimes(holds, releases, sourceLedgerEntryId);
    }

    private static SdcAllocationHoldRecord ToRecord(SdcAllocationHold hold) => new()
    {
        Id = hold.Id,
        TreasuryAccountId = hold.TreasuryAccountId,
        SourceLedgerEntryId = hold.SourceLedgerEntryId,
        AmountCentimes = hold.Amount.Centimes,
        Reason = hold.Reason,
        CreatedAtUtcUnixMs = hold.CreatedAtUtc.ToUnixTimeMilliseconds()
    };

    private static SdcAllocationHold FromRecord(SdcAllocationHoldRecord record) =>
        SdcAllocationHold.Rehydrate(
            record.Id,
            record.TreasuryAccountId,
            record.SourceLedgerEntryId,
            Money.FromCentimes(record.AmountCentimes),
            record.Reason,
            DateTimeOffset.FromUnixTimeMilliseconds(record.CreatedAtUtcUnixMs));

    private static SdcAllocationHoldReleaseRecord ToRecord(SdcAllocationHoldRelease release) => new()
    {
        Id = release.Id,
        HoldId = release.HoldId,
        AmountCentimes = release.Amount.Centimes,
        Reason = release.Reason,
        ReleasedAtUtcUnixMs = release.ReleasedAtUtc.ToUnixTimeMilliseconds()
    };

    private static bool HasFinancialContext(SdcClientLedgerEntry entry) =>
        entry.OfficeFileId is not null
        || entry.PromoterPartyId is not null
        || entry.RightsHolderPartyId is not null
        || entry.ProjectReference is not null
        || entry.PropertyUnitReference is not null;

    private static async Task ValidateFinancialContextAsync(
        OfficeDbContext context,
        SdcClientLedgerEntry entry,
        CancellationToken cancellationToken)
    {
        if (entry.OfficeFileId is Guid fileId
            && !await context.OfficeFiles.AsNoTracking().AnyAsync(file => file.Id == fileId, cancellationToken))
            throw new KeyNotFoundException($"Office file '{fileId}' does not exist.");

        if (entry.PromoterPartyId is Guid promoterId
            && !await context.Parties.AsNoTracking().AnyAsync(party => party.Id == promoterId, cancellationToken))
            throw new KeyNotFoundException($"Promoter party '{promoterId}' does not exist.");

        if (entry.RightsHolderPartyId is Guid rightsHolderId
            && !await context.Parties.AsNoTracking().AnyAsync(party => party.Id == rightsHolderId, cancellationToken))
            throw new KeyNotFoundException($"Rights-holder party '{rightsHolderId}' does not exist.");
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

    private static SdcClientLedgerContextRecord ToContextRecord(SdcClientLedgerEntry entry) => new()
    {
        LedgerEntryId = entry.Id,
        OfficeFileId = entry.OfficeFileId,
        PromoterPartyId = entry.PromoterPartyId,
        RightsHolderPartyId = entry.RightsHolderPartyId,
        ProjectReference = entry.ProjectReference,
        PropertyUnitReference = entry.PropertyUnitReference
    };

    private static async Task ValidateCorrectionAsync(
        OfficeDbContext context,
        SdcClientLedgerEntry entry,
        LedgerEntry source,
        CancellationToken cancellationToken)
    {
        if (entry.ReversesEntryId is not Guid originalId)
            throw new InvalidOperationException("A correction must identify the original client ledger entry.");

        var originalRecord = await context.SdcClientLedgerEntries.AsNoTracking()
            .Include(item => item.Context)
            .SingleOrDefaultAsync(
                item => item.Id == originalId
                    && item.PartyId == entry.PartyId
                    && item.SourceLedgerEntryId == source.Id,
                cancellationToken);
        if (originalRecord is null)
            throw new InvalidOperationException("The correction must refer to an entry for the same client and source SDC movement.");

        var original = FromRecord(originalRecord);
        if (original.EntryType == SdcClientLedgerEntryType.Correction)
            throw new InvalidOperationException("A correction cannot reverse another correction.");
        if (entry.Direction == original.Direction)
            throw new InvalidOperationException("A correction must reverse the original entry direction.");

        var alreadyReversedCentimes = await context.SdcClientLedgerEntries.AsNoTracking()
            .Where(item => item.ReversesEntryId == original.Id)
            .Select(item => item.AmountCentimes)
            .SumAsync(cancellationToken);
        var remainingCentimes = checked(original.Amount.Centimes - alreadyReversedCentimes);
        if (remainingCentimes <= 0 || entry.Amount.Centimes > remainingCentimes)
            throw new InvalidOperationException("The correction exceeds the amount remaining on the original client ledger entry.");

        var expectedSourceDirection = original.EntryType == SdcClientLedgerEntryType.Allocation
            ? LedgerDirection.Receipt
            : LedgerDirection.Disbursement;
        if (source.Direction != expectedSourceDirection || source.Status != LedgerEntryStatus.Posted)
            throw new InvalidOperationException("The original source SDC movement is no longer eligible for correction.");
    }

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

    private static PartyRecord ToRecord(Party party) => new()
    {
        Id = party.Id,
        DisplayName = party.DisplayName,
        PartyType = party.PartyType,
        Notes = party.Notes,
        CreatedAtUtcUnixMs = party.CreatedAtUtc.ToUnixTimeMilliseconds()
    };

    private static Party FromRecord(PartyRecord record) =>
        Party.Rehydrate(
            record.Id,
            record.DisplayName,
            record.PartyType,
            record.Notes,
            DateTimeOffset.FromUnixTimeMilliseconds(record.CreatedAtUtcUnixMs));

    private static SdcClientLedgerEntryRecord ToRecord(SdcClientLedgerEntry entry) => new()
    {
        Id = entry.Id,
        PartyId = entry.PartyId,
        TreasuryAccountId = entry.TreasuryAccountId,
        SourceLedgerEntryId = entry.SourceLedgerEntryId,
        EntryType = entry.EntryType,
        Direction = entry.Direction,
        AmountCentimes = entry.Amount.Centimes,
        OccurredOn = entry.OccurredOn,
        RecordedAtUtcUnixMs = entry.RecordedAtUtc.ToUnixTimeMilliseconds(),
        Reference = entry.Reference,
        Notes = entry.Notes,
        ReversesEntryId = entry.ReversesEntryId
    };

    private static SdcClientLedgerEntry FromRecord(SdcClientLedgerEntryRecord record) =>
        SdcClientLedgerEntry.Rehydrate(
            record.Id,
            record.PartyId,
            record.TreasuryAccountId,
            record.SourceLedgerEntryId,
            record.EntryType,
            record.Direction,
            Money.FromCentimes(record.AmountCentimes),
            record.OccurredOn,
            DateTimeOffset.FromUnixTimeMilliseconds(record.RecordedAtUtcUnixMs),
            record.Reference,
            record.Notes,
            record.ReversesEntryId,
            record.Context?.OfficeFileId,
            record.Context?.PromoterPartyId,
            record.Context?.RightsHolderPartyId,
            record.Context?.ProjectReference,
            record.Context?.PropertyUnitReference);

    private static LedgerEntry FromRecord(LedgerEntryRecord record) =>
        LedgerEntry.Rehydrate(
            record.Id,
            record.TreasuryAccountId,
            record.Direction,
            Money.FromCentimes(record.AmountCentimes),
            record.OccurredOn,
            DateTimeOffset.FromUnixTimeMilliseconds(record.RecordedAtUtcUnixMs),
            record.Reference,
            record.Notes,
            record.Status,
            record.EvidenceReference,
            record.PostedAtUtcUnixMs is long postedAt
                ? DateTimeOffset.FromUnixTimeMilliseconds(postedAt)
                : null);
}
