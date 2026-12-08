using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Infrastructure.Persistence;

public sealed class SqliteDepositSettlementRepository(
    SqliteOfficeDatabase database) : IDepositSettlementRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task AddAsync(
        DepositSettlement settlement,
        IReadOnlyList<DepositSettlementCheque> cheques,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settlement);
        ArgumentNullException.ThrowIfNull(cheques);

        return _database.WithContextAsync(async (context, token) =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(token);

            var deposit = await context.OfficeDeposits.SingleOrDefaultAsync(
                item => item.Id == settlement.DepositId, token);
            if (deposit is null)
                throw new KeyNotFoundException($"Deposit '{settlement.DepositId}' does not exist.");
            if (deposit.Status != OfficeDepositStatus.TaxVerified)
                throw new InvalidOperationException("Only a tax-verified deposit can be settled.");

            var verification = await context.TaxVerifications.AsNoTracking()
                .SingleOrDefaultAsync(item =>
                    item.Id == settlement.TaxVerificationId
                    && item.DepositId == deposit.Id, token);
            if (verification is null)
                throw new InvalidOperationException("The settlement tax verification does not match the deposit.");

            if (settlement.OriginalAmount.Centimes != deposit.OriginalAmountCentimes
                || settlement.TaxAmount.Centimes != verification.DocumentedDebtAmountCentimes
                || settlement.NetAmount.Centimes != deposit.OriginalAmountCentimes - verification.DocumentedDebtAmountCentimes
                || checked(settlement.TaxAmount.Centimes + settlement.NetAmount.Centimes) != settlement.OriginalAmount.Centimes)
                throw new InvalidOperationException("Settlement amounts must match the deposit and the documented tax debt exactly.");

            var alreadySettled = await context.DepositSettlements.AsNoTracking()
                .AnyAsync(item => item.DepositId == deposit.Id, token);
            if (alreadySettled)
                throw new InvalidOperationException("This deposit already has a settlement.");

            var expectedCount = (settlement.TaxAmount > Money.Zero ? 1 : 0)
                + (settlement.NetAmount > Money.Zero ? 1 : 0);
            if (cheques.Count != expectedCount)
                throw new InvalidOperationException("The settlement must contain exactly the positive-value tax and/or net cheques.");

            var taxCheques = cheques.Where(item => item.ChequeType == DepositSettlementChequeType.Tax).ToArray();
            var netCheques = cheques.Where(item => item.ChequeType == DepositSettlementChequeType.Net).ToArray();

            if (settlement.TaxAmount > Money.Zero)
            {
                if (taxCheques.Length != 1
                    || taxCheques[0].Amount.Centimes != settlement.TaxAmount.Centimes
                    || taxCheques[0].PayeePartyId != verification.TaxOfficePartyId)
                    throw new InvalidOperationException("The tax cheque must equal the documented debt and be payable to the issuing tax office.");
            }
            else if (taxCheques.Length != 0)
            {
                throw new InvalidOperationException("A zero-value tax cheque must not be created.");
            }

            if (settlement.NetAmount > Money.Zero)
            {
                if (netCheques.Length != 1
                    || netCheques[0].Amount.Centimes != settlement.NetAmount.Centimes
                    || netCheques[0].PayeePartyId != deposit.RightsHolderPartyId)
                    throw new InvalidOperationException("The net cheque must equal the remaining deposit and be payable to the rights-holder.");
            }
            else if (netCheques.Length != 0)
            {
                throw new InvalidOperationException("A zero-value net cheque must not be created.");
            }

            if (cheques.Any(item =>
                item.SettlementId != settlement.Id
                || item.TreasuryAccountId != deposit.TreasuryAccountId))
                throw new InvalidOperationException("Every settlement cheque must belong to the same settlement and treasury account as the deposit.");

            context.DepositSettlements.Add(ToRecord(settlement));
            foreach (var cheque in cheques)
                context.DepositSettlementCheques.Add(ToRecord(cheque));

            deposit.Status = OfficeDepositStatus.SettlementPrepared;
            await context.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        }, cancellationToken);
    }

    public Task<DepositSettlement?> GetByDepositIdAsync(
        Guid depositId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.DepositSettlements.AsNoTracking()
                .SingleOrDefaultAsync(item => item.DepositId == depositId, token);
            return record is null ? null : FromRecord(record);
        }, cancellationToken);

    public Task<IReadOnlyList<DepositSettlement>> ListAsync(
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<DepositSettlement>>(async (context, token) =>
        {
            var records = await context.DepositSettlements.AsNoTracking()
                .OrderByDescending(item => item.CreatedAtUtcUnixMs)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    public Task<DepositSettlementCheque?> GetChequeAsync(
        Guid chequeId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.DepositSettlementCheques.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == chequeId, token);
            return record is null ? null : FromRecord(record);
        }, cancellationToken);

    public Task<IReadOnlyList<DepositSettlementCheque>> ListChequesAsync(
        Guid settlementId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<DepositSettlementCheque>>(async (context, token) =>
        {
            var records = await context.DepositSettlementCheques.AsNoTracking()
                .Where(item => item.SettlementId == settlementId)
                .OrderBy(item => item.ChequeType)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    public Task<IReadOnlyList<DepositSettlementChequeEvent>> ListChequeEventsAsync(
        Guid chequeId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<DepositSettlementChequeEvent>>(async (context, token) =>
        {
            var records = await context.DepositSettlementChequeEvents.AsNoTracking()
                .Where(item => item.ChequeId == chequeId)
                .OrderBy(item => item.Sequence)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    public Task<IReadOnlyList<DepositSettlementChequeBatchEvent>> ListChequeBatchEventsAsync(
        Guid chequeId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<DepositSettlementChequeBatchEvent>>(async (context, token) =>
        {
            var records = await context.DepositSettlementChequeBatchEvents.AsNoTracking()
                .Where(item => item.ChequeId == chequeId)
                .OrderBy(item => item.Sequence)
                .ToListAsync(token);

            return records.Select(FromBatchEventRecord).ToArray();
        }, cancellationToken);

    public Task<IReadOnlyDictionary<Guid, IReadOnlyList<DepositSettlementChequeEvent>>> ListAllChequeEventsByChequeAsync(
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyDictionary<Guid, IReadOnlyList<DepositSettlementChequeEvent>>>(
            async (context, token) =>
            {
                var records = await context.DepositSettlementChequeEvents.AsNoTracking()
                    .OrderBy(item => item.ChequeId)
                    .ThenBy(item => item.Sequence)
                    .ToListAsync(token);

                return BuildEventMap(
                    records,
                    (DepositSettlementChequeEventRecord item) => item.ChequeId,
                    (DepositSettlementChequeEventRecord item) => FromRecord(item));
            },
            cancellationToken);

    public Task<IReadOnlyDictionary<Guid, IReadOnlyList<DepositSettlementChequeBatchEvent>>> ListAllChequeBatchEventsByChequeAsync(
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyDictionary<Guid, IReadOnlyList<DepositSettlementChequeBatchEvent>>>(
            async (context, token) =>
            {
                var records = await context.DepositSettlementChequeBatchEvents.AsNoTracking()
                    .OrderBy(item => item.ChequeId)
                    .ThenBy(item => item.Sequence)
                    .ToListAsync(token);

                return BuildEventMap(
                    records,
                    (DepositSettlementChequeBatchEventRecord item) => item.ChequeId,
                    (DepositSettlementChequeBatchEventRecord item) => FromBatchEventRecord(item));
            },
            cancellationToken);

    public Task AppendChequeEventAsync(
        DepositSettlementChequeEvent chequeEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chequeEvent);
        return _database.WithContextAsync(async (context, token) =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(token);

            var cheque = await context.DepositSettlementCheques
                .SingleOrDefaultAsync(item => item.Id == chequeEvent.ChequeId, token);
            if (cheque is null)
                throw new KeyNotFoundException($"Settlement cheque '{chequeEvent.ChequeId}' does not exist.");

            var reservedInPromoterBatch = await context.DepositSettlementChequeBatchEvents.AsNoTracking()
                .AnyAsync(item => item.ChequeId == cheque.Id
                    && item.EventType == DepositSettlementChequeBatchEventType.ConsolidatedIntoPromoterBatch, token);
            if (reservedInPromoterBatch)
                throw new InvalidOperationException("A net settlement cheque reserved in a promoter batch cannot be issued or cleared individually.");

            var events = await context.DepositSettlementChequeEvents.AsNoTracking()
                .Where(item => item.ChequeId == cheque.Id)
                .OrderBy(item => item.Sequence)
                .ToListAsync(token);
            var latest = events.LastOrDefault();
            var expectedSequence = (latest?.Sequence ?? 0) + 1;
            if (chequeEvent.Sequence != expectedSequence)
                throw new InvalidOperationException("The cheque event sequence is stale. Refresh and try again.");

            var currentStatus = latest is null
                ? DepositSettlementChequeStatus.Draft
                : DepositSettlementChequeEvent.ToStatus(latest.EventType);
            if (!DepositSettlementChequeEvent.IsAllowedTransition(currentStatus, chequeEvent.EventType))
                throw new InvalidOperationException($"Cheque status cannot transition from {currentStatus} to {chequeEvent.EventType}.");

            if (chequeEvent.EventType == DepositSettlementChequeEventType.Issued)
            {
                var normalizedChequeNumber = chequeEvent.ChequeNumber?.Trim() ?? string.Empty;
                var normalizedLower = normalizedChequeNumber.ToLowerInvariant();
                var numberAlreadyUsed = await context.DepositSettlementChequeEvents.AsNoTracking()
                    .AnyAsync(item => item.TreasuryAccountId == cheque.TreasuryAccountId
                        && item.ChequeNumber != null
                        && item.ChequeNumber.ToLower() == normalizedLower, token);
                var numberUsedInPromoterCheques = await context.PromoterPaymentCheques.AsNoTracking()
                    .AnyAsync(item => item.TreasuryAccountId == cheque.TreasuryAccountId
                        && item.ChequeNumber.ToLower() == normalizedLower, token);
                if (numberAlreadyUsed || numberUsedInPromoterCheques)
                    throw new InvalidOperationException("This cheque number is already registered for the selected treasury account.");
            }

            if (chequeEvent.EventType == DepositSettlementChequeEventType.Cleared)
            {
                if (chequeEvent.TreasuryLedgerEntryId is not Guid ledgerEntryId)
                    throw new InvalidOperationException("A cleared cheque must link to an actual treasury ledger entry.");

                var ledgerEntry = await context.LedgerEntries.AsNoTracking()
                    .SingleOrDefaultAsync(item => item.Id == ledgerEntryId
                        && item.TreasuryAccountId == cheque.TreasuryAccountId, token);
                if (ledgerEntry is null
                    || ledgerEntry.Status != LedgerEntryStatus.Posted
                    || ledgerEntry.Direction != LedgerDirection.Disbursement
                    || ledgerEntry.AmountCentimes != cheque.AmountCentimes)
                    throw new InvalidOperationException("The clearing ledger entry must be a posted disbursement for the exact cheque amount in the same treasury account.");

                var linkedInSettlement = await context.DepositSettlementChequeEvents.AsNoTracking()
                    .AnyAsync(item => item.TreasuryLedgerEntryId == ledgerEntryId, token);
                var linkedInPromoter = await context.PromoterPaymentChequeEvents.AsNoTracking()
                    .AnyAsync(item => item.TreasuryLedgerEntryId == ledgerEntryId, token);
                var linkedInClientPayment = await context.SdcClientLedgerEntries.AsNoTracking()
                    .AnyAsync(item => item.SourceLedgerEntryId == ledgerEntryId
                        && item.EntryType == SdcClientLedgerEntryType.Payment, token);
                if (linkedInSettlement || linkedInPromoter || linkedInClientPayment)
                    throw new InvalidOperationException("This posted disbursement is already linked to another cleared cheque or client payment.");
            }

            context.DepositSettlementChequeEvents.Add(ToRecord(chequeEvent, cheque.TreasuryAccountId));
            await context.SaveChangesAsync(token);

            await DepositSettlementCompletionUpdater.UpdateIfCompletedAsync(
                context, cheque.SettlementId, token);

            await context.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        }, cancellationToken);
    }

    private static DepositSettlementRecord ToRecord(DepositSettlement settlement) => new()
    {
        Id = settlement.Id,
        DepositId = settlement.DepositId,
        TaxVerificationId = settlement.TaxVerificationId,
        OriginalAmountCentimes = settlement.OriginalAmount.Centimes,
        TaxAmountCentimes = settlement.TaxAmount.Centimes,
        NetAmountCentimes = settlement.NetAmount.Centimes,
        CreatedAtUtcUnixMs = settlement.CreatedAtUtc.ToUnixTimeMilliseconds()
    };

    private static DepositSettlement FromRecord(DepositSettlementRecord record) =>
        DepositSettlement.Rehydrate(
            record.Id,
            record.DepositId,
            record.TaxVerificationId,
            Money.FromCentimes(record.OriginalAmountCentimes),
            Money.FromCentimes(record.TaxAmountCentimes),
            Money.FromCentimes(record.NetAmountCentimes),
            DateTimeOffset.FromUnixTimeMilliseconds(record.CreatedAtUtcUnixMs));

    private static DepositSettlementChequeRecord ToRecord(DepositSettlementCheque cheque) => new()
    {
        Id = cheque.Id,
        SettlementId = cheque.SettlementId,
        TreasuryAccountId = cheque.TreasuryAccountId,
        PayeePartyId = cheque.PayeePartyId,
        ChequeType = cheque.ChequeType,
        AmountCentimes = cheque.Amount.Centimes,
        CreatedAtUtcUnixMs = cheque.CreatedAtUtc.ToUnixTimeMilliseconds()
    };

    private static DepositSettlementCheque FromRecord(DepositSettlementChequeRecord record) =>
        DepositSettlementCheque.Rehydrate(
            record.Id,
            record.SettlementId,
            record.TreasuryAccountId,
            record.PayeePartyId,
            record.ChequeType,
            Money.FromCentimes(record.AmountCentimes),
            DateTimeOffset.FromUnixTimeMilliseconds(record.CreatedAtUtcUnixMs));

    private static DepositSettlementChequeEventRecord ToRecord(
        DepositSettlementChequeEvent chequeEvent,
        Guid treasuryAccountId) => new()
    {
        Id = chequeEvent.Id,
        ChequeId = chequeEvent.ChequeId,
        TreasuryAccountId = treasuryAccountId,
        Sequence = chequeEvent.Sequence,
        EventType = chequeEvent.EventType,
        OccurredAtUtcUnixMs = chequeEvent.OccurredAtUtc.ToUnixTimeMilliseconds(),
        RecordedAtUtcUnixMs = chequeEvent.RecordedAtUtc.ToUnixTimeMilliseconds(),
        ChequeNumber = chequeEvent.ChequeNumber,
        ChequeDate = chequeEvent.ChequeDate,
        EvidenceReference = chequeEvent.EvidenceReference,
        Notes = chequeEvent.Notes,
        TreasuryLedgerEntryId = chequeEvent.TreasuryLedgerEntryId
    };

    private static IReadOnlyDictionary<Guid, IReadOnlyList<TEvent>> BuildEventMap<TRecord, TEvent>(
        IEnumerable<TRecord> records,
        Func<TRecord, Guid> keySelector,
        Func<TRecord, TEvent> map) =>
        records
            .GroupBy(keySelector)
            .ToDictionary(
                group => group.Key,
                group => group.Select(map).ToArray() as IReadOnlyList<TEvent>);

    private static DepositSettlementChequeBatchEvent FromBatchEventRecord(
        DepositSettlementChequeBatchEventRecord item) => new(
            item.Id,
            item.ChequeId,
            item.TreasuryAccountId,
            item.Sequence,
            item.EventType,
            DateTimeOffset.FromUnixTimeMilliseconds(item.OccurredAtUtcUnixMs),
            DateTimeOffset.FromUnixTimeMilliseconds(item.RecordedAtUtcUnixMs),
            item.PromoterPaymentBatchId ?? Guid.Empty,
            item.PromoterPaymentBatchLineId ?? Guid.Empty,
            item.PromoterPaymentChequeId,
            item.EvidenceReference);

    private static DepositSettlementChequeEvent FromRecord(DepositSettlementChequeEventRecord record) =>
        DepositSettlementChequeEvent.Rehydrate(
            record.Id,
            record.ChequeId,
            record.Sequence,
            record.EventType,
            DateTimeOffset.FromUnixTimeMilliseconds(record.OccurredAtUtcUnixMs),
            DateTimeOffset.FromUnixTimeMilliseconds(record.RecordedAtUtcUnixMs),
            record.ChequeNumber,
            record.ChequeDate,
            record.EvidenceReference,
            record.Notes,
            record.TreasuryLedgerEntryId);
}
