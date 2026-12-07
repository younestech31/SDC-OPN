using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;

namespace NotaryPro.Infrastructure.Persistence;

public sealed class SqlitePromoterPaymentBatchRepository(
    SqliteOfficeDatabase database) : IPromoterPaymentBatchRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task<PromoterPaymentBatchSnapshot> CreateDraftAsync(
        PromoterPaymentEligibilityResult eligibility,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eligibility);
        if (eligibility.PromoterPartyId == Guid.Empty
            || eligibility.PeriodStart == DateOnly.MinValue
            || eligibility.PeriodEnd == DateOnly.MinValue
            || eligibility.PeriodEnd < eligibility.PeriodStart)
            throw new ArgumentException("A valid promoter and period are required.", nameof(eligibility));

        return _database.WithContextAsync(async (context, token) =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(token);

            var promoter = await context.Parties.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == eligibility.PromoterPartyId, token)
                ?? throw new KeyNotFoundException("The selected promoter no longer exists.");

            var sdcAccountId = await context.TreasuryAccounts.AsNoTracking()
                .Where(item => item.Code == TreasuryAccountCode.SDC && item.IsActive)
                .Select(item => item.Id)
                .SingleOrDefaultAsync(token);
            if (sdcAccountId == Guid.Empty)
                throw new InvalidOperationException("The SDC treasury account is missing or inactive.");

            var allocationIds = eligibility.EligibleCandidates
                .Where(item => item.SourceType is PromoterPaymentCandidateSourceType.BankLoanAllocation
                    or PromoterPaymentCandidateSourceType.ClientReceiptAllocation)
                .Select(item => item.Id).Distinct().ToArray();
            if (eligibility.EligibleCandidates.Count == 0)
                throw new InvalidOperationException("There are no eligible items to place in a draft.");

            var reservations = new Dictionary<Guid, long>();
            if (allocationIds.Length > 0)
            {
                var reservationRows = await (
                    from line in context.PromoterPaymentBatchLines.AsNoTracking()
                    join approvedBatch in context.PromoterPaymentBatches.AsNoTracking()
                        on line.BatchId equals approvedBatch.Id
                    where allocationIds.Contains(line.AllocationEntryId)
                        && approvedBatch.Status == PromoterPaymentBatchStatus.Approved
                        && line.Decision == PromoterPaymentBatchLineDecision.Included
                    group line by line.AllocationEntryId into grouped
                    select new { AllocationEntryId = grouped.Key, Amount = grouped.Sum(item => item.ProposedAmountCentimes) })
                    .ToListAsync(token);
                reservations = reservationRows.ToDictionary(
                    item => item.AllocationEntryId, item => item.Amount);
            }

            var batch = new PromoterPaymentBatchRecord
            {
                Id = Guid.NewGuid(),
                PromoterPartyId = promoter.Id,
                TreasuryAccountId = sdcAccountId,
                PeriodStart = eligibility.PeriodStart,
                PeriodEnd = eligibility.PeriodEnd,
                Status = PromoterPaymentBatchStatus.Draft,
                TotalAmountCentimes = 0,
                CreatedAtUtcUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };

            foreach (var candidate in eligibility.EligibleCandidates
                .OrderBy(item => item.SourceDate)
                .ThenBy(item => item.AllocationDate)
                .ThenBy(item => item.OfficeFileReference, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Id))
            {
                if (candidate.SourceType is not (PromoterPaymentCandidateSourceType.BankLoanAllocation
                    or PromoterPaymentCandidateSourceType.ClientReceiptAllocation))
                    continue;

                var availableAfterEligibilityRead = candidate.EligibleAmount.Centimes;
                var reservedAtEligibilityRead = candidate.ReservedAmount.Centimes;
                var currentReserved = reservations.TryGetValue(candidate.Id, out var amount) ? amount : 0L;
                if (reservedAtEligibilityRead < 0 || currentReserved < reservedAtEligibilityRead)
                    throw new InvalidOperationException("Approved reservations changed while eligibility was being read; refresh and create the draft again.");

                var newlyReserved = checked(currentReserved - reservedAtEligibilityRead);
                var available = checked(availableAfterEligibilityRead - newlyReserved);
                if (available < 0)
                    throw new InvalidOperationException("The amount available changed while creating the draft; refresh eligibility and try again.");
                if (available == 0)
                    continue;

                var allocationDate = candidate.AllocationDate
                    ?? throw new InvalidDataException("An eligible allocation is missing its allocation date.");

                batch.Lines.Add(new PromoterPaymentBatchLineRecord
                {
                    Id = Guid.NewGuid(),
                    BatchId = batch.Id,
                    AllocationEntryId = candidate.Id,
                    SourceLedgerEntryId = candidate.SourceLedgerEntryId
                        ?? throw new InvalidDataException("An eligible allocation is missing its SDC source entry."),
                    TreasuryAccountId = sdcAccountId,
                    SourceType = candidate.SourceType,
                    ClientPartyId = candidate.ClientPartyId
                        ?? throw new InvalidDataException("An eligible allocation is missing its client."),
                    OfficeFileId = candidate.OfficeFileId,
                    ClientName = candidate.ClientName ?? string.Empty,
                    OfficeFileReference = candidate.OfficeFileReference,
                    ProjectReference = candidate.ProjectReference,
                    PropertyUnitReference = candidate.PropertyUnitReference,
                    SourceDate = candidate.SourceDate,
                    AllocationDate = allocationDate,
                    SourceReference = candidate.SourceReference,
                    FundingReference = candidate.FundingReference,
                    FundingPartyName = candidate.FundingPartyName,
                    SourceAmountCentimes = candidate.SourceAmount.Centimes,
                    OriginalAllocatedAmountCentimes = candidate.OriginalAllocatedAmount.Centimes,
                    CorrectedAmountCentimes = candidate.CorrectedAmount.Centimes,
                    ReservedBeforeDraftCentimes = currentReserved,
                    AvailableAtDraftCentimes = available,
                    ProposedAmountCentimes = available,
                    Decision = PromoterPaymentBatchLineDecision.Included
                });
            }

            var depositNetCandidates = eligibility.EligibleCandidates
                .Where(item => item.SourceType == PromoterPaymentCandidateSourceType.DepositNet)
                .ToArray();

            if (depositNetCandidates.Length > 0)
            {
                var chequeIds = depositNetCandidates
                    .Select(item => item.SettlementChequeId
                        ?? throw new InvalidDataException("A deposit-net candidate is missing its settlement cheque."))
                    .ToArray();
                if (chequeIds.Distinct().Count() != chequeIds.Length
                    || depositNetCandidates.Any(item => item.Id == Guid.Empty
                        || item.Id != item.SettlementChequeId))
                    throw new InvalidDataException("The deposit-net candidate list contains duplicate or inconsistent cheque identifiers.");

                var cheques = await context.DepositSettlementCheques.AsNoTracking()
                    .Include(item => item.Events)
                    .Include(item => item.BatchEvents)
                    .Where(item => chequeIds.Contains(item.Id))
                    .ToDictionaryAsync(item => item.Id, token);
                var settlementIds = cheques.Values.Select(item => item.SettlementId).Distinct().ToArray();
                var settlements = await context.DepositSettlements.AsNoTracking()
                    .Where(item => settlementIds.Contains(item.Id))
                    .ToDictionaryAsync(item => item.Id, token);
                var depositIds = depositNetCandidates
                    .Select(item => item.DepositId
                        ?? throw new InvalidDataException("A deposit-net candidate is missing its deposit."))
                    .Distinct()
                    .ToArray();
                var deposits = await context.OfficeDeposits.AsNoTracking()
                    .Include(item => item.OfficeFile)
                    .Where(item => depositIds.Contains(item.Id))
                    .ToDictionaryAsync(item => item.Id, token);
                var sourceIds = depositNetCandidates
                    .Select(item => item.SourceLedgerEntryId
                        ?? throw new InvalidDataException("A deposit-net candidate is missing its source SDC receipt."))
                    .Distinct()
                    .ToArray();
                var sources = await context.LedgerEntries.AsNoTracking()
                    .Where(item => sourceIds.Contains(item.Id))
                    .ToDictionaryAsync(item => item.Id, token);

                foreach (var candidate in depositNetCandidates)
                {
                    var chequeId = candidate.SettlementChequeId!.Value;
                    var depositId = candidate.DepositId!.Value;
                    var sourceId = candidate.SourceLedgerEntryId!.Value;

                    if (!cheques.TryGetValue(chequeId, out var cheque)
                        || !settlements.TryGetValue(cheque.SettlementId, out var settlement)
                        || !deposits.TryGetValue(depositId, out var deposit)
                        || !sources.TryGetValue(sourceId, out var source))
                        throw new InvalidOperationException("A deposit-net candidate changed or disappeared; refresh eligibility and create the draft again.");

                    if (cheque.SettlementId != settlement.Id
                        || settlement.DepositId != deposit.Id
                        || deposit.TreasuryAccountId != sdcAccountId
                        || deposit.Status != OfficeDepositStatus.SettlementPrepared
                        || deposit.RightsHolderPartyId != promoter.Id
                        || (deposit.BeneficiaryPartyId.HasValue && deposit.BeneficiaryPartyId.Value != promoter.Id)
                        || deposit.OfficeFileId != candidate.OfficeFileId
                        || deposit.OccurredOn != candidate.SourceDate
                        || !string.Equals(deposit.Reference, candidate.SourceReference, StringComparison.Ordinal)
                        || deposit.SourceLedgerEntryId != source.Id
                        || deposit.OriginalAmountCentimes != settlement.OriginalAmountCentimes
                        || settlement.TaxAmountCentimes != candidate.CorrectedAmount.Centimes
                        || settlement.NetAmountCentimes != candidate.EligibleAmount.Centimes
                        || cheque.ChequeType != DepositSettlementChequeType.Net
                        || cheque.TreasuryAccountId != sdcAccountId
                        || cheque.PayeePartyId != promoter.Id
                        || cheque.AmountCentimes != settlement.NetAmountCentimes
                        || source.TreasuryAccountId != sdcAccountId
                        || source.Status != LedgerEntryStatus.Posted
                        || source.Direction != LedgerDirection.Receipt
                        || source.AmountCentimes != deposit.OriginalAmountCentimes
                        || deposit.OfficeFile is null
                        || !string.Equals(deposit.OfficeFile.Reference, candidate.OfficeFileReference, StringComparison.Ordinal)
                        || candidate.OriginalAllocatedAmount.Centimes != deposit.OriginalAmountCentimes
                        || candidate.SourceAmount.Centimes != deposit.OriginalAmountCentimes
                        || candidate.EligibleAmount.Centimes != settlement.NetAmountCentimes
                        || candidate.AllocationDate.HasValue
                        || candidate.ClientPartyId.HasValue
                        || candidate.ClientName is not null)
                        throw new InvalidOperationException("The deposit-net candidate no longer matches its verified deposit, SDC source receipt, rights-holder or net cheque.");

                    if (cheque.Events.Count > 0 || cheque.BatchEvents.Count > 0)
                        throw new InvalidOperationException("The net settlement cheque has already started an individual or promoter-batch lifecycle.");

                    batch.DepositNetLines.Add(new PromoterPaymentBatchDepositNetLineRecord
                    {
                        Id = Guid.NewGuid(),
                        BatchId = batch.Id,
                        DepositId = deposit.Id,
                        SettlementChequeId = cheque.Id,
                        SourceLedgerEntryId = source.Id,
                        TreasuryAccountId = sdcAccountId,
                        OfficeFileId = deposit.OfficeFileId,
                        SourceDate = deposit.OccurredOn,
                        SourceReference = deposit.Reference,
                        SourceAmountCentimes = deposit.OriginalAmountCentimes,
                        TaxAmountCentimes = settlement.TaxAmountCentimes,
                        NetAmountCentimes = settlement.NetAmountCentimes,
                        AvailableAtDraftCentimes = settlement.NetAmountCentimes,
                        ProposedAmountCentimes = settlement.NetAmountCentimes,
                        Decision = PromoterPaymentBatchLineDecision.Included
                    });
                }
            }

            if (batch.Lines.Count + batch.DepositNetLines.Count == 0)
                throw new InvalidOperationException("All previously eligible allocations and net deposits have already been reserved or are no longer available.");

            context.PromoterPaymentBatches.Add(batch);
            await context.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return await LoadSnapshotAsync(context, batch.Id, token);
        }, cancellationToken);
    }

    public Task<IReadOnlyList<PromoterPaymentBatchSnapshot>> ListAsync(
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<PromoterPaymentBatchSnapshot>>(async (context, token) =>
        {
            var ids = await context.PromoterPaymentBatches.AsNoTracking()
                .OrderByDescending(item => item.CreatedAtUtcUnixMs)
                .Select(item => item.Id)
                .ToListAsync(token);
            var snapshots = new List<PromoterPaymentBatchSnapshot>(ids.Count);
            foreach (var id in ids)
                snapshots.Add(await LoadSnapshotAsync(context, id, token));
            return snapshots;
        }, cancellationToken);

    public Task<PromoterPaymentBatchSnapshot?> GetAsync(
        Guid batchId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var exists = await context.PromoterPaymentBatches.AsNoTracking()
                .AnyAsync(item => item.Id == batchId, token);
            return exists ? await LoadSnapshotAsync(context, batchId, token) : null;
        }, cancellationToken);

    public Task<PromoterPaymentBatchSnapshot> ReviewLineAsync(
        Guid batchId,
        Guid lineId,
        PromoterPaymentBatchLineDecision decision,
        long proposedAmountCentimes,
        string? reason,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(token);
            var batch = await context.PromoterPaymentBatches
                .SingleOrDefaultAsync(item => item.Id == batchId, token)
                ?? throw new KeyNotFoundException("The promoter batch does not exist.");
            if (batch.Status != PromoterPaymentBatchStatus.Draft)
                throw new InvalidOperationException("Only a draft batch can be reviewed.");

            var line = await context.PromoterPaymentBatchLines
                .SingleOrDefaultAsync(item => item.Id == lineId && item.BatchId == batchId, token);
            var depositNetLine = line is null
                ? await context.PromoterPaymentBatchDepositNetLines
                    .SingleOrDefaultAsync(item => item.Id == lineId && item.BatchId == batchId, token)
                : null;
            if (line is null && depositNetLine is null)
                throw new KeyNotFoundException("The selected item does not belong to this batch.");

            var normalizedReason = NormalizeReason(reason);
            if (decision is PromoterPaymentBatchLineDecision.Excluded or PromoterPaymentBatchLineDecision.Deferred
                && string.IsNullOrWhiteSpace(normalizedReason))
                throw new InvalidOperationException("A reason is required when an item is excluded or deferred.");

            if (line is not null)
            {
                if (proposedAmountCentimes <= 0 || proposedAmountCentimes > line.AvailableAtDraftCentimes)
                    throw new ArgumentOutOfRangeException(nameof(proposedAmountCentimes),
                        "The proposed amount must be positive and cannot exceed the amount available when the draft was created.");
                if (decision == PromoterPaymentBatchLineDecision.Included
                    && proposedAmountCentimes < line.AvailableAtDraftCentimes
                    && string.IsNullOrWhiteSpace(normalizedReason))
                    throw new InvalidOperationException("A reason is required when only part of an available allocation is included.");

                var lastSequence = await context.PromoterPaymentBatchLineEvents.AsNoTracking()
                    .Where(item => item.LineId == line.Id)
                    .Select(item => (int?)item.Sequence)
                    .MaxAsync(token) ?? 0;

                context.PromoterPaymentBatchLineEvents.Add(new PromoterPaymentBatchLineEventRecord
                {
                    Id = Guid.NewGuid(),
                    BatchId = batchId,
                    LineId = lineId,
                    Sequence = checked(lastSequence + 1),
                    EventType = PromoterPaymentBatchLineEventType.Reviewed.ToString(),
                    PreviousDecision = line.Decision,
                    NewDecision = decision,
                    PreviousAmountCentimes = line.ProposedAmountCentimes,
                    NewAmountCentimes = proposedAmountCentimes,
                    Reason = normalizedReason,
                    RecordedAtUtcUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                });

                line.Decision = decision;
                line.ProposedAmountCentimes = proposedAmountCentimes;
                line.ReviewReason = normalizedReason;
            }
            else
            {
                var netLine = depositNetLine!;
                if (proposedAmountCentimes != netLine.NetAmountCentimes
                    || proposedAmountCentimes != netLine.AvailableAtDraftCentimes)
                    throw new ArgumentOutOfRangeException(nameof(proposedAmountCentimes),
                        "A net settlement cheque is indivisible and must be included for its exact full amount or excluded/deferred.");

                var lastSequence = await context.PromoterPaymentBatchDepositNetLineEvents.AsNoTracking()
                    .Where(item => item.LineId == netLine.Id)
                    .Select(item => (int?)item.Sequence)
                    .MaxAsync(token) ?? 0;

                context.PromoterPaymentBatchDepositNetLineEvents.Add(new PromoterPaymentBatchDepositNetLineEventRecord
                {
                    Id = Guid.NewGuid(),
                    BatchId = batchId,
                    LineId = lineId,
                    Sequence = checked(lastSequence + 1),
                    EventType = PromoterPaymentBatchLineEventType.Reviewed.ToString(),
                    PreviousDecision = netLine.Decision,
                    NewDecision = decision,
                    PreviousAmountCentimes = netLine.ProposedAmountCentimes,
                    NewAmountCentimes = proposedAmountCentimes,
                    Reason = normalizedReason,
                    RecordedAtUtcUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                });

                netLine.Decision = decision;
                netLine.ProposedAmountCentimes = proposedAmountCentimes;
                netLine.ReviewReason = normalizedReason;
            }

            await context.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return await LoadSnapshotAsync(context, batchId, token);
        }, cancellationToken);

    public Task<PromoterPaymentBatchSnapshot> ApproveAsync(
        Guid batchId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(token);
            var batch = await context.PromoterPaymentBatches
                .SingleOrDefaultAsync(item => item.Id == batchId, token)
                ?? throw new KeyNotFoundException("The promoter batch does not exist.");
            if (batch.Status != PromoterPaymentBatchStatus.Draft)
                throw new InvalidOperationException("Only a draft batch can be approved.");

            var lines = await context.PromoterPaymentBatchLines
                .Where(item => item.BatchId == batch.Id)
                .OrderBy(item => item.SourceDate)
                .ThenBy(item => item.AllocationDate)
                .ThenBy(item => item.Id)
                .ToListAsync(token);
            var depositNetLines = await context.PromoterPaymentBatchDepositNetLines
                .Where(item => item.BatchId == batch.Id)
                .OrderBy(item => item.SourceDate)
                .ThenBy(item => item.Id)
                .ToListAsync(token);
            var included = lines.Where(item => item.Decision == PromoterPaymentBatchLineDecision.Included).ToArray();
            var includedDepositNetLines = depositNetLines
                .Where(item => item.Decision == PromoterPaymentBatchLineDecision.Included)
                .ToArray();
            if (included.Length + includedDepositNetLines.Length == 0)
                throw new InvalidOperationException("The batch has no included items to approve.");

            var allocationIds = included.Select(item => item.AllocationEntryId).Distinct().ToArray();
            if (allocationIds.Length != included.Length)
                throw new InvalidDataException("The draft contains a duplicate allocation.");

            var allocations = await context.SdcClientLedgerEntries
                .Include(item => item.Context)
                .Where(item => allocationIds.Contains(item.Id))
                .ToDictionaryAsync(item => item.Id, token);

            var corrections = await context.SdcClientLedgerEntries.AsNoTracking()
                .Where(item => item.EntryType == SdcClientLedgerEntryType.Correction
                    && item.ReversesEntryId.HasValue
                    && allocationIds.Contains(item.ReversesEntryId.Value))
                .ToListAsync(token);
            var correctedByAllocation = corrections
                .GroupBy(item => item.ReversesEntryId!.Value)
                .ToDictionary(group => group.Key,
                    group => group.Aggregate(0L, (sum, item) => checked(sum + item.AmountCentimes)));

            var existingReservations = await (
                from line in context.PromoterPaymentBatchLines.AsNoTracking()
                join approvedBatch in context.PromoterPaymentBatches.AsNoTracking()
                    on line.BatchId equals approvedBatch.Id
                where allocationIds.Contains(line.AllocationEntryId)
                    && approvedBatch.Status == PromoterPaymentBatchStatus.Approved
                    && line.Decision == PromoterPaymentBatchLineDecision.Included
                group line by line.AllocationEntryId into grouped
                select new { AllocationEntryId = grouped.Key, Amount = grouped.Sum(item => item.ProposedAmountCentimes) })
                .ToDictionaryAsync(item => item.AllocationEntryId, item => item.Amount, token);

            var sourceIds = included.Select(item => item.SourceLedgerEntryId).Distinct().ToArray();
            var sources = await context.LedgerEntries.AsNoTracking()
                .Where(item => sourceIds.Contains(item.Id))
                .ToDictionaryAsync(item => item.Id, token);

            var incomingCheques = await context.IncomingLoanCheques.AsNoTracking()
                .Include(item => item.Events)
                .Where(item => item.Events.Any(chequeEvent =>
                    chequeEvent.EventType == IncomingLoanChequeEventType.Collected
                    && chequeEvent.SdcLedgerEntryId.HasValue
                    && sourceIds.Contains(chequeEvent.SdcLedgerEntryId.Value)))
                .ToListAsync(token);
            var chequeBySource = new Dictionary<Guid, IncomingLoanChequeRecord>();
            foreach (var cheque in incomingCheques)
            foreach (var chequeEvent in cheque.Events.Where(item =>
                item.EventType == IncomingLoanChequeEventType.Collected && item.SdcLedgerEntryId.HasValue))
            {
                if (!chequeBySource.TryAdd(chequeEvent.SdcLedgerEntryId!.Value, cheque))
                    throw new InvalidDataException("An SDC receipt is linked to multiple collected bank-loan cheques.");
            }

            long total = 0;
            foreach (var line in included)
            {
                if (!allocations.TryGetValue(line.AllocationEntryId, out var allocation)
                    || allocation.EntryType != SdcClientLedgerEntryType.Allocation
                    || allocation.Direction != LedgerDirection.Receipt
                    || allocation.TreasuryAccountId != batch.TreasuryAccountId
                    || allocation.PartyId != line.ClientPartyId
                    || allocation.Context?.PromoterPartyId != batch.PromoterPartyId
                    || allocation.Context.OfficeFileId != line.OfficeFileId)
                    throw new InvalidOperationException("An allocation's client, promoter, file or account changed; refresh eligibility and create a new draft.");

                if (!sources.TryGetValue(line.SourceLedgerEntryId, out var source)
                    || source.TreasuryAccountId != batch.TreasuryAccountId
                    || source.Status != LedgerEntryStatus.Posted
                    || source.Direction != LedgerDirection.Receipt
                    || source.OccurredOn != line.SourceDate)
                    throw new InvalidOperationException("The SDC receipt is no longer posted or no longer matches the saved source snapshot.");

                if (allocation.SourceLedgerEntryId != source.Id
                    || allocation.OccurredOn != line.AllocationDate)
                    throw new InvalidOperationException("The saved allocation no longer matches its source receipt or allocation date.");

                var corrected = correctedByAllocation.TryGetValue(allocation.Id, out var correctedAmount)
                    ? correctedAmount : 0L;
                var reserved = existingReservations.TryGetValue(allocation.Id, out var reservedAmount)
                    ? reservedAmount : 0L;
                var remaining = checked(allocation.AmountCentimes - corrected - reserved);
                if (corrected < 0 || remaining < 0 || line.ProposedAmountCentimes <= 0
                    || line.ProposedAmountCentimes > remaining)
                    throw new InvalidOperationException("The amount available for this allocation changed; refresh eligibility and create a new draft.");

                var isBankLoan = chequeBySource.ContainsKey(source.Id);
                if (line.SourceType == PromoterPaymentCandidateSourceType.BankLoanAllocation)
                {
                    if (!chequeBySource.TryGetValue(source.Id, out var cheque)
                        || cheque.BorrowerPartyId != allocation.PartyId
                        || cheque.OfficeFileId != line.OfficeFileId
                        || (cheque.PromoterPartyId.HasValue && cheque.PromoterPartyId.Value != batch.PromoterPartyId))
                        throw new InvalidOperationException("The collected bank-loan cheque no longer matches the borrower, file and promoter.");
                }
                else if (line.SourceType != PromoterPaymentCandidateSourceType.ClientReceiptAllocation || isBankLoan)
                {
                    throw new InvalidOperationException("The saved source type is no longer valid for this SDC receipt.");
                }

                if (line.ProposedAmountCentimes < line.AvailableAtDraftCentimes
                    && string.IsNullOrWhiteSpace(line.ReviewReason))
                    throw new InvalidOperationException("A reason is required for a partial allocation.");

                line.CorrectedAtApprovalCentimes = corrected;
                line.ReservedAtApprovalCentimes = reserved;
                line.AvailableAtApprovalCentimes = remaining;
                total = checked(total + line.ProposedAmountCentimes);
            }

            if (includedDepositNetLines.Length > 0)
            {
                var netChequeIds = includedDepositNetLines.Select(item => item.SettlementChequeId).ToArray();
                if (netChequeIds.Distinct().Count() != netChequeIds.Length)
                    throw new InvalidDataException("The draft contains a duplicate net settlement cheque.");

                var netDepositIds = includedDepositNetLines.Select(item => item.DepositId).Distinct().ToArray();
                var netSourceIds = includedDepositNetLines.Select(item => item.SourceLedgerEntryId).Distinct().ToArray();

                var netDeposits = await context.OfficeDeposits.AsNoTracking()
                    .Where(item => netDepositIds.Contains(item.Id))
                    .ToDictionaryAsync(item => item.Id, token);
                var netSettlements = await context.DepositSettlements.AsNoTracking()
                    .Where(item => netDepositIds.Contains(item.DepositId))
                    .ToDictionaryAsync(item => item.DepositId, token);
                var netCheques = await context.DepositSettlementCheques.AsNoTracking()
                    .Where(item => netChequeIds.Contains(item.Id))
                    .ToDictionaryAsync(item => item.Id, token);
                var netSources = await context.LedgerEntries.AsNoTracking()
                    .Where(item => netSourceIds.Contains(item.Id))
                    .ToDictionaryAsync(item => item.Id, token);
                var individuallyTouchedCheques = await context.DepositSettlementChequeEvents.AsNoTracking()
                    .Where(item => netChequeIds.Contains(item.ChequeId))
                    .Select(item => item.ChequeId)
                    .Distinct()
                    .ToArrayAsync(token);
                var alreadyBatchedCheques = await context.DepositSettlementChequeBatchEvents.AsNoTracking()
                    .Where(item => netChequeIds.Contains(item.ChequeId))
                    .Select(item => item.ChequeId)
                    .Distinct()
                    .ToArrayAsync(token);

                var netAccount = await context.TreasuryAccounts.AsNoTracking()
                    .SingleOrDefaultAsync(item => item.Id == batch.TreasuryAccountId, token);
                if (netAccount is null || netAccount.Code != TreasuryAccountCode.SDC || !netAccount.IsActive)
                    throw new InvalidOperationException("Deposit-net amounts can only be approved against the active SDC treasury account.");

                var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                foreach (var line in includedDepositNetLines)
                {
                    if (!netDeposits.TryGetValue(line.DepositId, out var deposit)
                        || !netSettlements.TryGetValue(line.DepositId, out var settlement)
                        || !netCheques.TryGetValue(line.SettlementChequeId, out var netCheque)
                        || !netSources.TryGetValue(line.SourceLedgerEntryId, out var source))
                        throw new InvalidOperationException("A deposit-net batch line references missing financial records; refresh eligibility and create a new draft.");

                    if (deposit.Status != OfficeDepositStatus.SettlementPrepared
                        || deposit.TreasuryAccountId != batch.TreasuryAccountId
                        || deposit.RightsHolderPartyId != batch.PromoterPartyId
                        || (deposit.BeneficiaryPartyId.HasValue && deposit.BeneficiaryPartyId.Value != batch.PromoterPartyId)
                        || deposit.SourceLedgerEntryId != source.Id
                        || deposit.OfficeFileId != line.OfficeFileId
                        || deposit.OccurredOn != line.SourceDate
                        || !string.Equals(deposit.Reference, line.SourceReference, StringComparison.Ordinal)
                        || settlement.DepositId != deposit.Id
                        || settlement.OriginalAmountCentimes != deposit.OriginalAmountCentimes
                        || settlement.OriginalAmountCentimes != line.SourceAmountCentimes
                        || settlement.TaxAmountCentimes != line.TaxAmountCentimes
                        || settlement.NetAmountCentimes != line.NetAmountCentimes
                        || line.AvailableAtDraftCentimes != line.NetAmountCentimes
                        || line.ProposedAmountCentimes != line.NetAmountCentimes
                        || netCheque.SettlementId != settlement.Id
                        || netCheque.ChequeType != DepositSettlementChequeType.Net
                        || netCheque.TreasuryAccountId != batch.TreasuryAccountId
                        || netCheque.PayeePartyId != deposit.RightsHolderPartyId
                        || netCheque.AmountCentimes != line.NetAmountCentimes
                        || source.TreasuryAccountId != batch.TreasuryAccountId
                        || source.Status != LedgerEntryStatus.Posted
                        || source.Direction != LedgerDirection.Receipt
                        || source.AmountCentimes != deposit.OriginalAmountCentimes)
                        throw new InvalidOperationException("A deposit-net batch line no longer matches its verified deposit, posted SDC source receipt or net settlement cheque.");

                    if (individuallyTouchedCheques.Contains(netCheque.Id)
                        || alreadyBatchedCheques.Contains(netCheque.Id))
                        throw new InvalidOperationException("A net settlement cheque has already entered an individual or promoter-batch lifecycle and cannot be reserved again.");

                    line.ReservedAtApprovalCentimes = 0;
                    line.AvailableAtApprovalCentimes = line.NetAmountCentimes;
                    context.DepositSettlementChequeBatchEvents.Add(new DepositSettlementChequeBatchEventRecord
                    {
                        Id = Guid.NewGuid(),
                        ChequeId = netCheque.Id,
                        TreasuryAccountId = batch.TreasuryAccountId,
                        Sequence = 1,
                        EventType = DepositSettlementChequeBatchEventType.ConsolidatedIntoPromoterBatch,
                        OccurredAtUtcUnixMs = now,
                        RecordedAtUtcUnixMs = now,
                        PromoterPaymentBatchId = batch.Id,
                        PromoterPaymentBatchLineId = line.Id,
                        PromoterPaymentChequeId = null,
                        EvidenceReference = null
                    });

                    total = checked(total + line.ProposedAmountCentimes);
                }
            }

            if (total <= 0)
                throw new InvalidOperationException("An approved batch must have a positive total.");

            // Persist the approval-time line snapshot while the parent is
            // still Draft; database triggers intentionally forbid line updates
            // after the batch header transitions to Approved.
            await context.SaveChangesAsync(token);

            batch.TotalAmountCentimes = total;
            batch.Status = PromoterPaymentBatchStatus.Approved;
            batch.ApprovedAtUtcUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            await context.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return await LoadSnapshotAsync(context, batch.Id, token);
        }, cancellationToken);

    public Task<PromoterPaymentBatchSnapshot> CancelDraftAsync(
        Guid batchId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(token);
            var batch = await context.PromoterPaymentBatches
                .SingleOrDefaultAsync(item => item.Id == batchId, token)
                ?? throw new KeyNotFoundException("The promoter batch does not exist.");

            if (batch.Status != PromoterPaymentBatchStatus.Draft)
                throw new InvalidOperationException("Only a draft promoter batch can be cancelled.");

            batch.Status = PromoterPaymentBatchStatus.Cancelled;
            batch.ApprovedAtUtcUnixMs = null;
            await context.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return await LoadSnapshotAsync(context, batch.Id, token);
        }, cancellationToken);

    private static string? NormalizeReason(string? reason)
    {
        var value = reason?.Trim();
        if (string.IsNullOrEmpty(value))
            return null;
        if (value.Length > 300 || value.Any(char.IsControl))
            throw new ArgumentException("A review reason must be at most 300 characters and contain no control characters.", nameof(reason));
        return value;
    }

    private static async Task<PromoterPaymentBatchSnapshot> LoadSnapshotAsync(
        OfficeDbContext context,
        Guid batchId,
        CancellationToken cancellationToken)
    {
        var batch = await context.PromoterPaymentBatches.AsNoTracking()
            .Include(item => item.PromoterParty)
            .Include(item => item.Lines)
            .Include(item => item.DepositNetLines)
                .ThenInclude(item => item.OfficeFile)
            .SingleOrDefaultAsync(item => item.Id == batchId, cancellationToken)
            ?? throw new KeyNotFoundException("The promoter batch does not exist.");

        var lines = batch.Lines
            .Select(item => new PromoterPaymentBatchLineSnapshot(
                item.Id, item.AllocationEntryId, item.SourceLedgerEntryId, item.SourceType,
                item.ClientName, item.OfficeFileReference, item.ProjectReference, item.PropertyUnitReference,
                item.SourceDate, item.AllocationDate, item.SourceReference, item.FundingReference, item.FundingPartyName,
                item.SourceAmountCentimes, item.OriginalAllocatedAmountCentimes, item.CorrectedAmountCentimes,
                item.ReservedBeforeDraftCentimes, item.AvailableAtDraftCentimes, item.ProposedAmountCentimes,
                item.Decision, item.ReviewReason, item.CorrectedAtApprovalCentimes,
                item.ReservedAtApprovalCentimes, item.AvailableAtApprovalCentimes))
            .Concat(batch.DepositNetLines.Select(item => new PromoterPaymentBatchLineSnapshot(
                item.Id, null, item.SourceLedgerEntryId, PromoterPaymentCandidateSourceType.DepositNet,
                null, item.OfficeFile?.Reference ?? string.Empty, null, null,
                item.SourceDate, null, item.SourceReference, item.FundingReference, item.FundingPartyName,
                item.SourceAmountCentimes, item.SourceAmountCentimes, item.TaxAmountCentimes,
                0, item.AvailableAtDraftCentimes, item.ProposedAmountCentimes,
                item.Decision, item.ReviewReason, null, item.ReservedAtApprovalCentimes,
                item.AvailableAtApprovalCentimes, item.DepositId, item.SettlementChequeId)))
            .OrderBy(item => item.SourceDate)
            .ThenBy(item => item.AllocationDate)
            .ThenBy(item => item.Id)
            .ToArray();

        return new PromoterPaymentBatchSnapshot(
            batch.Id,
            batch.PromoterPartyId,
            batch.PromoterParty?.DisplayName ?? string.Empty,
            batch.TreasuryAccountId,
            batch.PeriodStart,
            batch.PeriodEnd,
            batch.Status,
            batch.TotalAmountCentimes,
            DateTimeOffset.FromUnixTimeMilliseconds(batch.CreatedAtUtcUnixMs),
            batch.ApprovedAtUtcUnixMs.HasValue
                ? DateTimeOffset.FromUnixTimeMilliseconds(batch.ApprovedAtUtcUnixMs.Value)
                : null,
            lines);
    }
}
