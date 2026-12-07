using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>
/// Extracts pre-batch promoter candidates from posted SDC receipts and recorded
/// client allocations. It does not create, reserve, approve, or pay a batch.
/// </summary>
public sealed class SqlitePromoterPaymentEligibilityRepository(
    SqliteOfficeDatabase database) : IPromoterPaymentEligibilityRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task<PromoterPaymentEligibilityResult> GetCandidatesAsync(
        Guid promoterPartyId,
        DateOnly periodStart,
        DateOnly periodEnd,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var promoter = await context.Parties.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == promoterPartyId, token);
            if (promoter is null)
                throw new KeyNotFoundException($"Promoter party '{promoterPartyId}' does not exist.");

            var sdcAccountId = await context.TreasuryAccounts.AsNoTracking()
                .Where(item => item.Code == TreasuryAccountCode.SDC && item.IsActive)
                .Select(item => item.Id)
                .SingleOrDefaultAsync(token);
            if (sdcAccountId == Guid.Empty)
                throw new InvalidOperationException("The SDC treasury account is missing or inactive.");

            var sourceRecords = await context.LedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == sdcAccountId
                    && item.Status == LedgerEntryStatus.Posted
                    && item.Direction == LedgerDirection.Receipt
                    && item.OccurredOn >= periodStart
                    && item.OccurredOn <= periodEnd)
                .OrderBy(item => item.OccurredOn)
                .ThenBy(item => item.RecordedAtUtcUnixMs)
                .ToListAsync(token);

            var sourceIds = sourceRecords.Select(item => item.Id).ToArray();
            // A deposit source receipt is represented by its net settlement cheque,
            // not as a client allocation. Excluding it here prevents counting
            // the same incoming funds once as an allocation and again as a deposit.
            var depositSourceLedgerEntryIds = await context.OfficeDeposits.AsNoTracking()
                .Where(item => item.SourceLedgerEntryId.HasValue)
                .Select(item => item.SourceLedgerEntryId!.Value)
                .ToArrayAsync(token);
            var depositSourcesWithAllocations = depositSourceLedgerEntryIds.Length == 0
                ? new HashSet<Guid>()
                : (await context.SdcClientLedgerEntries.AsNoTracking()
                    .Where(item => item.EntryType == SdcClientLedgerEntryType.Allocation
                        && item.SourceLedgerEntryId.HasValue
                        && depositSourceLedgerEntryIds.Contains(item.SourceLedgerEntryId.Value))
                    .Select(item => item.SourceLedgerEntryId!.Value)
                    .Distinct()
                    .ToArrayAsync(token))
                    .ToHashSet();

            var allocationRecords = sourceIds.Length == 0
                ? []
                : await context.SdcClientLedgerEntries.AsNoTracking()
                    .Include(item => item.Context)
                    .Where(item => item.TreasuryAccountId == sdcAccountId
                        && item.EntryType == SdcClientLedgerEntryType.Allocation
                        && item.Direction == LedgerDirection.Receipt
                        && item.Context != null
                        && item.Context.PromoterPartyId == promoterPartyId
                        && item.SourceLedgerEntryId.HasValue
                        && sourceIds.Contains(item.SourceLedgerEntryId.Value)
                        && !depositSourceLedgerEntryIds.Contains(item.SourceLedgerEntryId.Value)
                        && item.OccurredOn >= periodStart
                        && item.OccurredOn <= periodEnd)
                    .OrderBy(item => item.OccurredOn)
                    .ThenBy(item => item.RecordedAtUtcUnixMs)
                    .ThenBy(item => item.Id)
                    .ToListAsync(token);

            var allocationIds = allocationRecords.Select(item => item.Id).ToArray();
            var correctionRecords = allocationIds.Length == 0
                ? []
                : await context.SdcClientLedgerEntries.AsNoTracking()
                    .Where(item => item.EntryType == SdcClientLedgerEntryType.Correction
                        && item.ReversesEntryId.HasValue
                        && allocationIds.Contains(item.ReversesEntryId.Value))
                    .ToListAsync(token);

            var correctionsByAllocation = correctionRecords
                .GroupBy(item => item.ReversesEntryId!.Value)
                .ToDictionary(
                    group => group.Key,
                    group => group.Aggregate(0L, (total, item) => checked(total + item.AmountCentimes)));

            var reservationRows = allocationIds.Length == 0
                ? []
                : await (
                    from line in context.PromoterPaymentBatchLines.AsNoTracking()
                    join batch in context.PromoterPaymentBatches.AsNoTracking()
                        on line.BatchId equals batch.Id
                    where allocationIds.Contains(line.AllocationEntryId)
                        && batch.Status == PromoterPaymentBatchStatus.Approved
                        && line.Decision == PromoterPaymentBatchLineDecision.Included
                    select new { line.AllocationEntryId, line.ProposedAmountCentimes })
                    .ToListAsync(token);

            var reservationsByAllocation = reservationRows
                .GroupBy(item => item.AllocationEntryId)
                .ToDictionary(
                    group => group.Key,
                    group => group.Aggregate(0L, (total, item) => checked(total + item.ProposedAmountCentimes)));

            var clientIds = allocationRecords.Select(item => item.PartyId).Distinct().ToArray();
            var fileIds = allocationRecords
                .Where(item => item.Context?.OfficeFileId is not null)
                .Select(item => item.Context!.OfficeFileId)
                .Distinct()
                .ToArray();

            var clients = clientIds.Length == 0
                ? new Dictionary<Guid, PartyRecord>()
                : await context.Parties.AsNoTracking()
                    .Where(item => clientIds.Contains(item.Id))
                    .ToDictionaryAsync(item => item.Id, token);

            var files = fileIds.Length == 0
                ? new Dictionary<Guid, OfficeFileRecord>()
                : await context.OfficeFiles.AsNoTracking()
                    .Where(item => fileIds.Contains(item.Id))
                    .ToDictionaryAsync(item => item.Id, token);

            var incomingCheques = sourceIds.Length == 0
                ? []
                : await context.IncomingLoanCheques.AsNoTracking()
                    .Include(item => item.Events)
                    .Where(item => item.Events.Any(loanEvent =>
                        loanEvent.EventType == IncomingLoanChequeEventType.Collected
                        && loanEvent.SdcLedgerEntryId.HasValue
                        && sourceIds.Contains(loanEvent.SdcLedgerEntryId.Value)))
                    .ToListAsync(token);

            var bankPartyIds = incomingCheques.Select(item => item.BankPartyId).Distinct().ToArray();
            var bankParties = bankPartyIds.Length == 0
                ? new Dictionary<Guid, PartyRecord>()
                : await context.Parties.AsNoTracking()
                    .Where(item => bankPartyIds.Contains(item.Id))
                    .ToDictionaryAsync(item => item.Id, token);

            var incomingChequeBySource = new Dictionary<Guid, IncomingLoanChequeRecord>();
            foreach (var cheque in incomingCheques)
            {
                foreach (var chequeEvent in cheque.Events.Where(item =>
                    item.EventType == IncomingLoanChequeEventType.Collected
                    && item.SdcLedgerEntryId.HasValue))
                {
                    var sourceId = chequeEvent.SdcLedgerEntryId!.Value;
                    if (!incomingChequeBySource.TryAdd(sourceId, cheque))
                        throw new InvalidDataException("An SDC receipt is linked to more than one collected bank-loan cheque.");
                }
            }

            var sourceById = sourceRecords.ToDictionary(item => item.Id);
            var eligible = new List<PromoterPaymentCandidate>();
            var blocked = new List<PromoterPaymentBlockedItem>();

            foreach (var allocation in allocationRecords)
            {
                if (!allocation.SourceLedgerEntryId.HasValue || !sourceById.TryGetValue(allocation.SourceLedgerEntryId.Value, out var source))
                    continue;

                var correctedCentimes = correctionsByAllocation.TryGetValue(allocation.Id, out var corrected)
                    ? corrected
                    : 0L;
                var correctedRemainingCentimes = checked(allocation.AmountCentimes - correctedCentimes);
                var reservedCentimes = reservationsByAllocation.TryGetValue(allocation.Id, out var reserved)
                    ? reserved
                    : 0L;
                var remainingCentimes = checked(correctedRemainingCentimes - reservedCentimes);
                if (correctedCentimes < 0 || correctedRemainingCentimes < 0
                    || reservedCentimes < 0 || remainingCentimes < 0)
                    throw new InvalidDataException("Corrections or approved batch reservations exceed the original allocation amount.");
                if (remainingCentimes == 0)
                    continue;

                var fileId = allocation.Context?.OfficeFileId;
                if (fileId is null || !files.TryGetValue(fileId.Value, out var officeFile))
                {
                    blocked.Add(new PromoterPaymentBlockedItem(
                        allocation.Id,
                        PromoterPaymentCandidateSourceType.ClientReceiptAllocation,
                        source.OccurredOn,
                        source.Reference ?? source.Id.ToString("D"),
                        fileId,
                        null,
                        Money.FromCentimes(remainingCentimes),
                        "التخصيص لا يرتبط بملف توثيق صالح؛ يلزم استكمال مرجع الملف قبل إدراجه في دفعة المرقي."));
                    continue;
                }

                if (!clients.TryGetValue(allocation.PartyId, out var client))
                    throw new InvalidDataException($"Client party '{allocation.PartyId}' is missing.");

                incomingChequeBySource.TryGetValue(source.Id, out var loanCheque);
                if (loanCheque is not null)
                {
                    var mismatch =
                        loanCheque.BorrowerPartyId != allocation.PartyId
                        || loanCheque.OfficeFileId != fileId.Value
                        || (loanCheque.PromoterPartyId is Guid chequePromoterId
                            && chequePromoterId != promoterPartyId);

                    if (mismatch)
                    {
                        blocked.Add(new PromoterPaymentBlockedItem(
                            allocation.Id,
                            PromoterPaymentCandidateSourceType.BankLoanAllocation,
                            source.OccurredOn,
                            loanCheque.ChequeNumber,
                            fileId,
                            officeFile.Reference,
                            Money.FromCentimes(remainingCentimes),
                            "بيانات شيك القرض لا تتطابق مع الزبون أو الملف أو المرقي المسجل في التخصيص؛ يلزم تصحيح الربط قبل إدراجه."));
                        continue;
                    }
                }

                var sourceType = loanCheque is null
                    ? PromoterPaymentCandidateSourceType.ClientReceiptAllocation
                    : PromoterPaymentCandidateSourceType.BankLoanAllocation;

                eligible.Add(new PromoterPaymentCandidate(
                    allocation.Id,
                    sourceType,
                    promoterPartyId,
                    promoter.DisplayName,
                    allocation.PartyId,
                    client.DisplayName,
                    fileId.Value,
                    officeFile.Reference,
                    allocation.Context?.ProjectReference ?? loanCheque?.ProjectReference,
                    allocation.Context?.PropertyUnitReference ?? loanCheque?.PropertyUnitReference,
                    source.OccurredOn,
                    allocation.OccurredOn,
                    source.Reference ?? source.Id.ToString("D"),
                    loanCheque is null
                        ? null
                        : $"{loanCheque.ChequeNumber} | {loanCheque.LoanReference}",
                    loanCheque is not null && bankParties.TryGetValue(loanCheque.BankPartyId, out var bankParty)
                        ? bankParty.DisplayName
                        : null,
                    Money.FromCentimes(source.AmountCentimes),
                    Money.FromCentimes(allocation.AmountCentimes),
                    Money.FromCentimes(correctedCentimes),
                    Money.FromCentimes(reservedCentimes),
                    Money.FromCentimes(remainingCentimes),
                    source.Id,
                    null,
                    null));
            }

            var matchingDeposits = await context.OfficeDeposits.AsNoTracking()
                .Include(item => item.OfficeFile)
                .Where(item => item.TreasuryAccountId == sdcAccountId
                    && item.OccurredOn >= periodStart
                    && item.OccurredOn <= periodEnd
                    && item.RightsHolderPartyId == promoterPartyId
                    && (!item.BeneficiaryPartyId.HasValue
                        || item.BeneficiaryPartyId == promoterPartyId))
                .OrderBy(item => item.OccurredOn)
                .ThenBy(item => item.Reference)
                .ToListAsync(token);

            var matchingDepositIds = matchingDeposits.Select(item => item.Id).ToArray();
            var taxVerificationsByDeposit = matchingDepositIds.Length == 0
                ? new Dictionary<Guid, TaxVerificationRecord>()
                : await context.TaxVerifications.AsNoTracking()
                    .Where(item => matchingDepositIds.Contains(item.DepositId))
                    .ToDictionaryAsync(item => item.DepositId, token);

            var settlementsByDeposit = matchingDepositIds.Length == 0
                ? new Dictionary<Guid, DepositSettlementRecord>()
                : await context.DepositSettlements.AsNoTracking()
                    .Include(item => item.Cheques)
                        .ThenInclude(item => item.Events)
                    .Include(item => item.Cheques)
                        .ThenInclude(item => item.BatchEvents)
                    .Where(item => matchingDepositIds.Contains(item.DepositId))
                    .ToDictionaryAsync(item => item.DepositId, token);

            var depositSourceIds = matchingDeposits
                .Where(item => item.SourceLedgerEntryId.HasValue)
                .Select(item => item.SourceLedgerEntryId!.Value)
                .Distinct()
                .ToArray();
            var depositSources = depositSourceIds.Length == 0
                ? new Dictionary<Guid, LedgerEntryRecord>()
                : await context.LedgerEntries.AsNoTracking()
                    .Where(item => depositSourceIds.Contains(item.Id))
                    .ToDictionaryAsync(item => item.Id, token);

            foreach (var deposit in matchingDeposits)
            {
                taxVerificationsByDeposit.TryGetValue(deposit.Id, out var taxVerification);
                settlementsByDeposit.TryGetValue(deposit.Id, out var settlement);

                if (deposit.Status == OfficeDepositStatus.PendingTaxVerification)
                {
                    blocked.Add(new PromoterPaymentBlockedItem(
                        deposit.Id,
                        PromoterPaymentCandidateSourceType.DepositNet,
                        deposit.OccurredOn,
                        deposit.Reference,
                        deposit.OfficeFileId,
                        deposit.OfficeFile?.Reference,
                        Money.FromCentimes(deposit.OriginalAmountCentimes),
                        "الوديعة لم تستكمل التحقق الجبائي؛ لا يمكن اعتماد صافي نهائي."));
                    continue;
                }

                var netAmountCentimes = settlement?.NetAmountCentimes
                    ?? (taxVerification is null
                        ? 0L
                        : checked(deposit.OriginalAmountCentimes - taxVerification.DocumentedDebtAmountCentimes));

                if (netAmountCentimes <= 0)
                    continue;

                var netCheque = settlement?.Cheques
                    .SingleOrDefault(item => item.ChequeType == DepositSettlementChequeType.Net);

                string? blockedReason = deposit.Status switch
                {
                    OfficeDepositStatus.PendingTaxVerification =>
                        "الوديعة لم تستكمل التحقق الجبائي؛ لا يمكن اعتماد صافي نهائي.",
                    OfficeDepositStatus.TaxVerified =>
                        "تم التحقق الجبائي لكن لم تُحضّر تسوية الوديعة وشيك الصافي بعد.",
                    OfficeDepositStatus.SettlementPrepared when netCheque is null =>
                        "لا يوجد شيك صافٍ موجب مرتبط بالتسوية.",
                    OfficeDepositStatus.SettlementPrepared when netCheque!.Events.Count > 0 =>
                        "بدأت دورة شيك الصافي بصورة فردية؛ لا يجوز إدراجه في دفعة مجمعة.",
                    OfficeDepositStatus.SettlementPrepared when netCheque!.BatchEvents.Count > 0 =>
                        "شيك الصافي محجوز أو مدفوع من خلال دفعة مرقٍ سابقة.",
                    OfficeDepositStatus.SettlementPrepared when deposit.SourceLedgerEntryId is null =>
                        "الوديعة لا ترتبط بقيد قبض SDC مصدر؛ لا تُحتسب ضمن الأموال المحصلة.",
                    OfficeDepositStatus.SettlementPrepared
                        when deposit.SourceLedgerEntryId is Guid sourceId
                            && depositSourcesWithAllocations.Contains(sourceId) =>
                        "قيد قبض الوديعة مستخدم مسبقاً في تخصيص زبون؛ يجب معالجة التعارض قبل أهلية الصافي.",
                    OfficeDepositStatus.SettlementPrepared when deposit.OfficeFile is null =>
                        "الوديعة لا ترتبط بملف توثيق صالح.",
                    OfficeDepositStatus.SettlementPrepared =>
                        null,
                    OfficeDepositStatus.Settled =>
                        "تمت تسوية الوديعة؛ لا يجوز إعادة إدراج صافيها في دفعة أخرى.",
                    OfficeDepositStatus.Cancelled =>
                        "الوديعة ملغاة.",
                    _ => "الوديعة غير مؤهلة."
                };

                if (blockedReason is null)
                {
                    if (netCheque is null
                        || netCheque.ChequeType != DepositSettlementChequeType.Net
                        || netCheque.AmountCentimes != netAmountCentimes
                        || netCheque.PayeePartyId != deposit.RightsHolderPartyId)
                    {
                        blockedReason = "بيانات شيك الصافي لا تطابق تسوية الوديعة أو صاحب الحق.";
                    }
                    else if (deposit.SourceLedgerEntryId is not Guid sourceId
                        || !depositSources.TryGetValue(sourceId, out var source)
                        || source.TreasuryAccountId != sdcAccountId
                        || source.Status != LedgerEntryStatus.Posted
                        || source.Direction != LedgerDirection.Receipt
                        || source.AmountCentimes != deposit.OriginalAmountCentimes)
                    {
                        blockedReason = "قيد مصدر الوديعة ليس قبض SDC مرحّلاً بالمبلغ الأصلي المطابق.";
                    }
                    else
                    {
                        eligible.Add(new PromoterPaymentCandidate(
                            netCheque.Id,
                            PromoterPaymentCandidateSourceType.DepositNet,
                            promoterPartyId,
                            promoter.DisplayName,
                            null,
                            null,
                            deposit.OfficeFileId,
                            deposit.OfficeFile!.Reference,
                            null,
                            null,
                            deposit.OccurredOn,
                            null,
                            deposit.Reference,
                            null,
                            null,
                            Money.FromCentimes(deposit.OriginalAmountCentimes),
                            Money.FromCentimes(deposit.OriginalAmountCentimes),
                            Money.FromCentimes(settlement!.TaxAmountCentimes),
                            Money.Zero,
                            Money.FromCentimes(netAmountCentimes),
                            source.Id,
                            deposit.Id,
                            netCheque.Id));
                        continue;
                    }
                }

                blocked.Add(new PromoterPaymentBlockedItem(
                    netCheque?.Id ?? deposit.Id,
                    PromoterPaymentCandidateSourceType.DepositNet,
                    deposit.OccurredOn,
                    deposit.Reference,
                    deposit.OfficeFileId,
                    deposit.OfficeFile?.Reference,
                    Money.FromCentimes(netAmountCentimes),
                    blockedReason));
            }

            var orderedEligible = eligible
                .OrderBy(item => item.SourceDate)
                .ThenBy(item => item.AllocationDate)
                .ThenBy(item => item.OfficeFileReference, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Id)
                .ToArray();
            var orderedBlocked = blocked
                .OrderBy(item => item.SourceDate)
                .ThenBy(item => item.SourceReference, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Id)
                .ToArray();

            var totalCentimes = orderedEligible.Aggregate(
                0L, (total, item) => checked(total + item.EligibleAmount.Centimes));

            return new PromoterPaymentEligibilityResult(
                promoterPartyId,
                promoter.DisplayName,
                periodStart,
                periodEnd,
                orderedEligible,
                orderedBlocked,
                Money.FromCentimes(totalCentimes));
        }, cancellationToken);
}
