using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;

namespace NotaryPro.Infrastructure.Persistence;

public sealed class SqlitePromoterPaymentChequeRepository(
    SqliteOfficeDatabase database) : IPromoterPaymentChequeRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task<PromoterPaymentChequeSnapshot> IssueAsync(
        Guid batchId,
        string chequeNumber,
        DateOnly chequeDate,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(token);

            var batch = await context.PromoterPaymentBatches
                .Include(item => item.PromoterParty)
                .Include(item => item.TreasuryAccount)
                .Include(item => item.Lines)
                .Include(item => item.DepositNetLines)
                .SingleOrDefaultAsync(item => item.Id == batchId, token)
                ?? throw new KeyNotFoundException("The promoter batch does not exist.");

            if (batch.Status != PromoterPaymentBatchStatus.Approved
                || batch.ApprovedAtUtcUnixMs is null)
                throw new InvalidOperationException("A cheque can only be issued for an approved promoter batch.");

            var included = batch.Lines
                .Where(item => item.Decision == PromoterPaymentBatchLineDecision.Included)
                .ToArray();
            var includedDepositNetLines = batch.DepositNetLines
                .Where(item => item.Decision == PromoterPaymentBatchLineDecision.Included)
                .ToArray();
            var lineTotal = included.Aggregate(
                0L, (sum, item) => checked(sum + item.ProposedAmountCentimes));
            lineTotal = includedDepositNetLines.Aggregate(
                lineTotal, (sum, item) => checked(sum + item.ProposedAmountCentimes));
            if (included.Length + includedDepositNetLines.Length == 0
                || lineTotal <= 0
                || lineTotal != batch.TotalAmountCentimes)
                throw new InvalidDataException("The approved batch total does not match all included allocation and net-deposit lines.");

            if (includedDepositNetLines.Length > 0)
            {
                var netLineIds = includedDepositNetLines.Select(item => item.Id).ToArray();
                var reservedRows = await context.DepositSettlementChequeBatchEvents.AsNoTracking()
                    .Where(item => item.PromoterPaymentBatchId == batch.Id
                        && item.PromoterPaymentBatchLineId.HasValue
                        && netLineIds.Contains(item.PromoterPaymentBatchLineId.Value)
                        && item.EventType == DepositSettlementChequeBatchEventType.ConsolidatedIntoPromoterBatch)
                    .ToListAsync(token);
                if (reservedRows.Count != includedDepositNetLines.Length
                    || reservedRows.Select(item => item.PromoterPaymentBatchLineId).Distinct().Count() != includedDepositNetLines.Length
                    || reservedRows.Any(item => item.PromoterPaymentChequeId.HasValue))
                    throw new InvalidDataException("Every included net-deposit line must have exactly one valid batch reservation before cheque issue.");

                foreach (var line in includedDepositNetLines)
                {
                    var reserved = reservedRows.SingleOrDefault(item => item.PromoterPaymentBatchLineId == line.Id);
                    if (reserved is null
                        || reserved.ChequeId != line.SettlementChequeId
                        || reserved.Sequence != 1)
                        throw new InvalidDataException("A net-deposit reservation does not match its approved batch line.");
                }
            }

            if (batch.TreasuryAccount is null
                || batch.TreasuryAccount.Code != TreasuryAccountCode.SDC
                || !batch.TreasuryAccount.IsActive)
                throw new InvalidOperationException("The promoter cheque must be drawn on the active SDC treasury account.");

            if (batch.PromoterParty is null)
                throw new InvalidDataException("The approved batch promoter party is missing.");

            var existing = await context.PromoterPaymentCheques.AsNoTracking()
                .AnyAsync(item => item.BatchId == batchId, token);
            if (existing)
                throw new InvalidOperationException("A cheque has already been issued for this approved batch.");

            var normalizedChequeLower = chequeNumber.Trim().ToLowerInvariant();
            var numberInUse = await context.PromoterPaymentCheques.AsNoTracking()
                .AnyAsync(item => item.TreasuryAccountId == batch.TreasuryAccountId
                    && item.ChequeNumber.ToLower() == normalizedChequeLower, token);
            var numberInSettlementUse = await context.DepositSettlementChequeEvents.AsNoTracking()
                .AnyAsync(item => item.TreasuryAccountId == batch.TreasuryAccountId
                    && item.ChequeNumber != null
                    && item.ChequeNumber.ToLower() == normalizedChequeLower, token);
            if (numberInUse || numberInSettlementUse)
                throw new InvalidOperationException("This cheque number is already registered for the SDC account.");

            var record = new PromoterPaymentChequeRecord
            {
                Id = Guid.NewGuid(),
                BatchId = batch.Id,
                TreasuryAccountId = batch.TreasuryAccountId,
                PayeePartyId = batch.PromoterPartyId,
                ChequeNumber = chequeNumber,
                ChequeDate = chequeDate,
                AmountCentimes = batch.TotalAmountCentimes,
                IssuedAtUtcUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };
            context.PromoterPaymentCheques.Add(record);
            await context.SaveChangesAsync(token);
            var issuedAt = DateTimeOffset.FromUnixTimeMilliseconds(record.IssuedAtUtcUnixMs);
            var issuedEvent = PromoterPaymentChequeEvent.Create(
                record.Id,
                record.TreasuryAccountId,
                1,
                PromoterPaymentChequeEventType.Issued,
                issuedAt,
                issuedAt,
                null,
                null,
                null);
            context.PromoterPaymentChequeEvents.Add(ToRecord(issuedEvent));
            await context.SaveChangesAsync(token);
            await transaction.CommitAsync(token);

            return new PromoterPaymentChequeSnapshot(
                record.Id,
                record.BatchId,
                record.TreasuryAccountId,
                batch.TreasuryAccount.Code.ToString(),
                record.PayeePartyId,
                batch.PromoterParty.DisplayName,
                record.ChequeNumber,
                record.ChequeDate,
                record.AmountCentimes,
                DateTimeOffset.FromUnixTimeMilliseconds(record.IssuedAtUtcUnixMs));
        }, cancellationToken);

    public Task<PromoterPaymentChequeSnapshot?> GetByBatchIdAsync(
        Guid batchId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.PromoterPaymentCheques.AsNoTracking()
                .Include(item => item.TreasuryAccount)
                .Include(item => item.PayeeParty)
                .SingleOrDefaultAsync(item => item.BatchId == batchId, token);
            if (record is null)
                return null;

            return ToChequeSnapshot(record);
        }, cancellationToken);

    public Task<PromoterPaymentChequeLifecycleSnapshot?> GetLifecycleByBatchIdAsync(
        Guid batchId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.PromoterPaymentCheques.AsNoTracking()
                .Include(item => item.TreasuryAccount)
                .Include(item => item.PayeeParty)
                .Include(item => item.Events)
                .SingleOrDefaultAsync(item => item.BatchId == batchId, token);
            return record is null ? null : ToLifecycleSnapshot(record);
        }, cancellationToken);

    public Task<PromoterPaymentChequeLifecycleSnapshot?> GetLifecycleByIdAsync(
        Guid chequeId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.PromoterPaymentCheques.AsNoTracking()
                .Include(item => item.TreasuryAccount)
                .Include(item => item.PayeeParty)
                .Include(item => item.Events)
                .SingleOrDefaultAsync(item => item.Id == chequeId, token);
            return record is null ? null : ToLifecycleSnapshot(record);
        }, cancellationToken);

    public Task<IReadOnlyList<PromoterPaymentChequeLifecycleSnapshot>> ListAllLifecyclesAsync(
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<PromoterPaymentChequeLifecycleSnapshot>>(async (context, token) =>
        {
            var records = await context.PromoterPaymentCheques.AsNoTracking()
                .Include(item => item.TreasuryAccount)
                .Include(item => item.PayeeParty)
                .Include(item => item.Events)
                .OrderByDescending(item => item.IssuedAtUtcUnixMs)
                .ToListAsync(token);
            return records.Select(ToLifecycleSnapshot).ToArray();
        }, cancellationToken);

    private static PromoterPaymentChequeLifecycleSnapshot ToLifecycleSnapshot(PromoterPaymentChequeRecord record)
    {
        var events = record.Events
            .OrderBy(item => item.Sequence)
            .Select(FromRecord)
            .ToArray();
        if (events.Length == 0)
            throw new InvalidDataException("The promoter cheque is missing its initial Issued event.");

        return new PromoterPaymentChequeLifecycleSnapshot(
            ToChequeSnapshot(record),
            PromoterPaymentChequeEvent.ToStatus(events[^1].EventType),
            events);
    }

    public Task AddEventAsync(
        PromoterPaymentChequeEvent chequeEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chequeEvent);
        return _database.WithContextAsync(async (context, token) =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(token);

            var cheque = await context.PromoterPaymentCheques.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == chequeEvent.ChequeId, token)
                ?? throw new KeyNotFoundException($"Promoter cheque '{chequeEvent.ChequeId}' does not exist.");
            if (cheque.TreasuryAccountId != chequeEvent.TreasuryAccountId)
                throw new InvalidOperationException("The cheque event must reference the same SDC account as the issued cheque.");

            var events = await context.PromoterPaymentChequeEvents.AsNoTracking()
                .Where(item => item.ChequeId == cheque.Id)
                .OrderBy(item => item.Sequence)
                .ToListAsync(token);
            if (events.Count == 0)
                throw new InvalidDataException("The promoter cheque is missing its initial Issued event.");
            if (chequeEvent.Sequence != events[^1].Sequence + 1)
                throw new InvalidOperationException("The promoter cheque event sequence is stale. Refresh and retry.");

            var currentStatus = PromoterPaymentChequeEvent.ToStatus(events[^1].EventType);
            if (!PromoterPaymentChequeEvent.IsAllowedTransition(currentStatus, chequeEvent.EventType))
                throw new InvalidOperationException($"The promoter cheque cannot transition from {currentStatus} to {chequeEvent.EventType}.");

            if (chequeEvent.EventType == PromoterPaymentChequeEventType.Cleared)
            {
                var account = await context.TreasuryAccounts.AsNoTracking()
                    .SingleOrDefaultAsync(item => item.Id == cheque.TreasuryAccountId, token);
                if (account is null || account.Code != TreasuryAccountCode.SDC)
                    throw new InvalidOperationException("A promoter cheque can only be cleared against the SDC treasury account.");

                var ledgerEntryId = chequeEvent.TreasuryLedgerEntryId
                    ?? throw new InvalidOperationException("A cleared promoter cheque must reference a posted SDC disbursement.");
                var ledgerEntry = await context.LedgerEntries.AsNoTracking()
                    .SingleOrDefaultAsync(item => item.Id == ledgerEntryId
                        && item.TreasuryAccountId == cheque.TreasuryAccountId, token);
                if (ledgerEntry is null
                    || ledgerEntry.Status != LedgerEntryStatus.Posted
                    || ledgerEntry.Direction != LedgerDirection.Disbursement
                    || ledgerEntry.AmountCentimes != cheque.AmountCentimes)
                    throw new InvalidOperationException("The linked SDC ledger entry must be a posted disbursement for the exact cheque amount.");

                var alreadyLinked = await context.PromoterPaymentChequeEvents.AsNoTracking()
                    .AnyAsync(item => item.TreasuryLedgerEntryId == ledgerEntryId, token);
                var linkedInSettlement = await context.DepositSettlementChequeEvents.AsNoTracking()
                    .AnyAsync(item => item.TreasuryLedgerEntryId == ledgerEntryId, token);
                var linkedInClientPayment = await context.SdcClientLedgerEntries.AsNoTracking()
                    .AnyAsync(item => item.SourceLedgerEntryId == ledgerEntryId
                        && item.EntryType == SdcClientLedgerEntryType.Payment, token);
                if (alreadyLinked || linkedInSettlement || linkedInClientPayment)
                    throw new InvalidOperationException("This SDC disbursement is already linked to another cleared cheque or client payment.");
            }
            else if (chequeEvent.TreasuryLedgerEntryId is not null)
            {
                throw new InvalidOperationException("Only a Cleared event may reference a treasury ledger entry.");
            }

            context.PromoterPaymentChequeEvents.Add(ToRecord(chequeEvent));
            await context.SaveChangesAsync(token);

            if (chequeEvent.EventType == PromoterPaymentChequeEventType.Cleared)
            {
                var approvedNetLines = await context.PromoterPaymentBatchDepositNetLines.AsNoTracking()
                    .Where(item => item.BatchId == cheque.BatchId
                        && item.Decision == PromoterPaymentBatchLineDecision.Included)
                    .OrderBy(item => item.Id)
                    .ToListAsync(token);

                if (approvedNetLines.Count > 0)
                {
                    var expectedLineIds = approvedNetLines.Select(item => item.Id).ToArray();
                    var reservationEvents = await context.DepositSettlementChequeBatchEvents.AsNoTracking()
                        .Where(item => item.PromoterPaymentBatchId == cheque.BatchId
                            && item.PromoterPaymentBatchLineId.HasValue
                            && expectedLineIds.Contains(item.PromoterPaymentBatchLineId.Value)
                            && item.EventType == DepositSettlementChequeBatchEventType.ConsolidatedIntoPromoterBatch)
                        .ToDictionaryAsync(item => item.PromoterPaymentBatchLineId!.Value, token);

                    if (reservationEvents.Count != approvedNetLines.Count)
                        throw new InvalidDataException("A cleared promoter cheque has missing or duplicate net-deposit reservation evidence.");

                    var occurredAt = chequeEvent.OccurredAtUtc.ToUnixTimeMilliseconds();
                    var recordedAt = chequeEvent.RecordedAtUtc.ToUnixTimeMilliseconds();
                    foreach (var line in approvedNetLines)
                    {
                        if (!reservationEvents.TryGetValue(line.Id, out var reservation)
                            || reservation.ChequeId != line.SettlementChequeId
                            || reservation.Sequence != 1)
                            throw new InvalidDataException("A net-deposit reservation does not match the approved promoter batch line.");

                        context.DepositSettlementChequeBatchEvents.Add(new DepositSettlementChequeBatchEventRecord
                        {
                            Id = Guid.NewGuid(),
                            ChequeId = line.SettlementChequeId,
                            TreasuryAccountId = line.TreasuryAccountId,
                            Sequence = 2,
                            EventType = DepositSettlementChequeBatchEventType.PaidThroughPromoterBatch,
                            OccurredAtUtcUnixMs = occurredAt,
                            RecordedAtUtcUnixMs = recordedAt,
                            PromoterPaymentBatchId = cheque.BatchId,
                            PromoterPaymentBatchLineId = line.Id,
                            PromoterPaymentChequeId = cheque.Id,
                            EvidenceReference = chequeEvent.EvidenceReference
                        });
                    }

                    await context.SaveChangesAsync(token);

                    var expectedChequeIds = approvedNetLines
                        .Select(item => item.SettlementChequeId)
                        .Distinct()
                        .ToArray();
                    var settlementIds = await context.DepositSettlementCheques.AsNoTracking()
                        .Where(item => expectedChequeIds.Contains(item.Id))
                        .Select(item => item.SettlementId)
                        .Distinct()
                        .ToListAsync(token);
                    foreach (var settlementId in settlementIds)
                        await DepositSettlementCompletionUpdater.UpdateIfCompletedAsync(context, settlementId, token);

                    await context.SaveChangesAsync(token);
                }
            }

            await transaction.CommitAsync(token);
        }, cancellationToken);
    }

    private static PromoterPaymentChequeSnapshot ToChequeSnapshot(PromoterPaymentChequeRecord record) =>
        new(
            record.Id,
            record.BatchId,
            record.TreasuryAccountId,
            record.TreasuryAccount?.Code.ToString() ?? "SDC",
            record.PayeePartyId,
            record.PayeeParty?.DisplayName ?? string.Empty,
            record.ChequeNumber,
            record.ChequeDate,
            record.AmountCentimes,
            DateTimeOffset.FromUnixTimeMilliseconds(record.IssuedAtUtcUnixMs));

    private static PromoterPaymentChequeEventRecord ToRecord(PromoterPaymentChequeEvent chequeEvent) => new()
    {
        Id = chequeEvent.Id,
        ChequeId = chequeEvent.ChequeId,
        TreasuryAccountId = chequeEvent.TreasuryAccountId,
        Sequence = chequeEvent.Sequence,
        EventType = chequeEvent.EventType,
        OccurredAtUtcUnixMs = chequeEvent.OccurredAtUtc.ToUnixTimeMilliseconds(),
        RecordedAtUtcUnixMs = chequeEvent.RecordedAtUtc.ToUnixTimeMilliseconds(),
        EvidenceReference = chequeEvent.EvidenceReference,
        Notes = chequeEvent.Notes,
        TreasuryLedgerEntryId = chequeEvent.TreasuryLedgerEntryId
    };

    private static PromoterPaymentChequeEvent FromRecord(PromoterPaymentChequeEventRecord record) =>
        PromoterPaymentChequeEvent.Rehydrate(
            record.Id,
            record.ChequeId,
            record.TreasuryAccountId,
            record.Sequence,
            record.EventType,
            DateTimeOffset.FromUnixTimeMilliseconds(record.OccurredAtUtcUnixMs),
            DateTimeOffset.FromUnixTimeMilliseconds(record.RecordedAtUtcUnixMs),
            record.EvidenceReference,
            record.Notes,
            record.TreasuryLedgerEntryId);
}
