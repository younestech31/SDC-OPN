using System.Globalization;
using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Web.Contracts;

namespace NotaryPro.Web.Services;

public static class WorkspaceSnapshotBuilder
{
    /// <summary>
    /// Builds the full workspace snapshot. All reads run inside one shared
    /// authenticated SQLCipher connection scope (PERF-01): the ~30 repository
    /// reads neither reopen, decrypt and re-verify the encrypted database nor
    /// observe a half-applied write, because the database gate is held for the
    /// whole scope and no other request can write meanwhile.
    /// </summary>
    public static Task<WorkspaceSnapshotDto> BuildAsync(
        UnlockedWorkspaceRuntime runtime,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(runtime);

        return runtime.Database.WithSharedConnectionAsync(
            token => BuildWithinSharedConnectionAsync(runtime, token),
            cancellationToken);
    }

    private static async Task<WorkspaceSnapshotDto> BuildWithinSharedConnectionAsync(
        UnlockedWorkspaceRuntime runtime,
        CancellationToken cancellationToken)
    {
        var opnAccountId = await runtime.OpnLedgerRepository.GetAccountIdAsync(cancellationToken);
        var sdcAccountId = await runtime.SdcLedgerRepository.GetAccountIdAsync(cancellationToken);

        var opnBalance = await runtime.OpnLedger.GetPostedBalanceAsync(cancellationToken);
        var sdcBalance = await runtime.SdcLedger.GetPostedBalanceAsync(cancellationToken);
        var opnCounts = await runtime.OpnLedgerRepository.GetStatusCountsAsync(cancellationToken);
        var sdcCounts = await runtime.SdcLedgerRepository.GetStatusCountsAsync(cancellationToken);
        var opnEntries = await runtime.OpnLedger.ListRecentAsync(500, cancellationToken);
        var sdcEntries = await runtime.SdcLedger.ListRecentAsync(500, cancellationToken);

        var opnStatements = await runtime.Reconciliation.ListStatementsAsync(TreasuryAccountCode.OPN, cancellationToken);
        var sdcStatements = await runtime.Reconciliation.ListStatementsAsync(TreasuryAccountCode.SDC, cancellationToken);
        var opnStatementLines = await runtime.ReconciliationRepository.ListStatementLinesByAccountAsync(opnAccountId, cancellationToken);
        var sdcStatementLines = await runtime.ReconciliationRepository.ListStatementLinesByAccountAsync(sdcAccountId, cancellationToken);
        // Statement totals must cover their full periods, not the ledger's
        // 500-entry display window. One range query per account avoids N+1.
        var opnStatementEntries = await LoadStatementEntriesAsync(runtime, opnAccountId, opnStatements, cancellationToken);
        var sdcStatementEntries = await LoadStatementEntriesAsync(runtime, sdcAccountId, sdcStatements, cancellationToken);

        var files = await runtime.Workspace.GetFilesAsync(cancellationToken);
        var movements = await runtime.Workspace.GetRecentMovementsAsync(500, cancellationToken);
        var baseDashboard = await runtime.Workspace.GetDashboardAsync(cancellationToken);
        var legacyParties = await runtime.LegacyParties.GetPartiesAsync(cancellationToken);

        var parties = await runtime.ClientSubledger.ListClientsAsync(cancellationToken);
        var partyFileRoles = await runtime.PartyFileRoles.ListAllAsync(cancellationToken);
        var sdcAvailability = await runtime.ClientSubledger.ListSdcSourceAvailabilityAsync(cancellationToken);
        var clientEntries = await runtime.ClientSubledger.ListAllClientLedgerEntriesAsync(cancellationToken);
        var holds = await runtime.ClientSubledger.ListAllocationHoldsAsync(cancellationToken);
        var holdReleases = await runtime.ClientSubledgerRepository.ListAllHoldReleasesAsync(cancellationToken);
        var loanCheques = await runtime.IncomingLoanCheques.ListAsync(cancellationToken);
        var deposits = await runtime.OfficeDeposits.ListAsync(cancellationToken);
        var taxVerifications = await runtime.TaxVerifications.ListAsync(cancellationToken);
        var settlements = await runtime.DepositSettlements.ListAsync(cancellationToken);
        // PERF-01: every settlement cheque's event history is loaded in two
        // queries for the whole snapshot instead of two queries per cheque.
        var settlementChequeEvents =
            await runtime.DepositSettlementRepository.ListAllChequeEventsByChequeAsync(cancellationToken);
        var settlementChequeBatchEvents =
            await runtime.DepositSettlementRepository.ListAllChequeBatchEventsByChequeAsync(cancellationToken);
        var promoterBatches = await runtime.PromoterBatches.ListAsync(cancellationToken);
        var promoterChequeLifecycles = await runtime.PromoterCheques.ListAllLifecyclesAsync(cancellationToken);

        var partyNames = parties.ToDictionary(p => p.Id, p => p.DisplayName);
        var fileRefs = files.ToDictionary(f => f.Id, f => f.Reference);
        var fileIdByRef = files.ToDictionary(f => f.Reference, f => f.Id.ToString("D"), StringComparer.OrdinalIgnoreCase);
        // Availability already contains the full posted SDC history, including
        // sources older than the display window. Preserve recent entries as a
        // fallback for any legacy reference to a non-posted source.
        var sdcEntryById = sdcEntries.ToDictionary(e => e.Id);
        foreach (var available in sdcAvailability)
            sdcEntryById.TryAdd(available.Source.Id, available.Source);
        var opnStatementEntryById = opnStatementEntries.ToDictionary(e => e.Id);
        var sdcStatementEntryById = sdcStatementEntries.ToDictionary(e => e.Id);

        var accountsDto = new TreasuryAccountDto[]
        {
            new(
                opnAccountId.ToString("D"),
                "OPN",
                "حساب المكتب الخاص (OPN)",
                IsActive: true,
                opnBalance.Centimes,
                opnCounts.Pending,
                opnCounts.Posted),
            new(
                sdcAccountId.ToString("D"),
                "SDC",
                "حساب ودائع وأموال الزبائن (SDC)",
                IsActive: true,
                sdcBalance.Centimes,
                sdcCounts.Pending,
                sdcCounts.Posted)
        };

        // The display window is the latest 500 entries, but its opening balance
        // must include the posted entries outside the window for each account.
        var opnRunning = ComputeRunningBalances(opnEntries, opnBalance.Centimes);
        var sdcRunning = ComputeRunningBalances(sdcEntries, sdcBalance.Centimes);

        var opnEntriesDto = opnEntries.Select(e => MapLedgerEntry(e, "OPN", opnRunning)).ToArray();
        var sdcEntriesDto = sdcEntries.Select(e => MapLedgerEntry(e, "SDC", sdcRunning)).ToArray();

        // Statements & Reconciliation summaries (computed in O(N) without N+1 queries)
        var opnLinesByStmt = opnStatementLines.GroupBy(l => l.StatementId).ToDictionary(g => g.Key, g => (IReadOnlyList<TreasuryStatementLine>)g.ToArray());
        var sdcLinesByStmt = sdcStatementLines.GroupBy(l => l.StatementId).ToDictionary(g => g.Key, g => (IReadOnlyList<TreasuryStatementLine>)g.ToArray());

        var statementsDto = opnStatements
            .Select(stmt => MapStatement(stmt, "OPN", opnLinesByStmt.GetValueOrDefault(stmt.Id, []), opnStatementEntries, opnStatementEntryById))
            .Concat(sdcStatements.Select(stmt => MapStatement(stmt, "SDC", sdcLinesByStmt.GetValueOrDefault(stmt.Id, []), sdcStatementEntries, sdcStatementEntryById)))
            .OrderByDescending(s => s.PeriodEnd, StringComparer.Ordinal)
            .ThenByDescending(s => s.RecordedAtUtcUnixMs)
            .ToArray();

        var partiesDto = parties.Select(p => new PartyDto(
            p.Id.ToString("D"),
            p.DisplayName,
            p.PartyType.ToString(),
            p.Notes,
            p.CreatedAtUtc.ToUnixTimeMilliseconds())).ToArray();

        var partyFileRolesDto = partyFileRoles.Select(r => new PartyFileRoleDto(
            r.Id.ToString("D"),
            r.PartyId.ToString("D"),
            partyNames.GetValueOrDefault(r.PartyId, "—"),
            r.OfficeFileId.ToString("D"),
            fileRefs.GetValueOrDefault(r.OfficeFileId, "—"),
            r.Role.ToString(),
            r.CreatedAtUtc.ToUnixTimeMilliseconds())).ToArray();

        var depositRefBySourceId = deposits
            .Where(d => d.SourceLedgerEntryId.HasValue)
            .ToDictionary(d => d.SourceLedgerEntryId!.Value, d => d.Reference);

        var loanChequeNumBySourceId = new Dictionary<Guid, string>();
        foreach (var lc in loanCheques)
        {
            var collectedEvt = lc.Events.LastOrDefault(ev => ev.EventType == IncomingLoanChequeEventType.Collected && ev.SdcLedgerEntryId.HasValue);
            if (collectedEvt?.SdcLedgerEntryId is Guid sdcId)
                loanChequeNumBySourceId[sdcId] = lc.Cheque.ChequeNumber;
        }

        var sdcSourceReceiptsDto = sdcAvailability
            .Where(a => a.Source.Direction == LedgerDirection.Receipt)
            .Select(a => new SdcSourceReceiptDto(
                a.Source.Id.ToString("D"),
                FormatDate(a.Source.OccurredOn),
                a.Source.Amount.Centimes,
                a.Source.Reference,
                a.Source.EvidenceReference,
                a.Source.Notes,
                a.DistributedAmount.Centimes,
                a.HeldAmount.Centimes,
                a.AvailableAmount.Centimes,
                loanChequeNumBySourceId.GetValueOrDefault(a.Source.Id),
                depositRefBySourceId.GetValueOrDefault(a.Source.Id)))
            .ToArray();

        // Determine reversed original entries
        var reversedEntryTotalByOriginalId = clientEntries
            .Where(ce => ce.EntryType == SdcClientLedgerEntryType.Correction && ce.ReversesEntryId.HasValue)
            .GroupBy(ce => ce.ReversesEntryId!.Value)
            .ToDictionary(g => g.Key, g => g.Aggregate(0L, (sum, item) => checked(sum + item.Amount.Centimes)));

        var sdcClientEntriesDto = clientEntries.Select(ce =>
        {
            sdcEntryById.TryGetValue(ce.SourceLedgerEntryId, out var src);
            var isReversed = ce.EntryType != SdcClientLedgerEntryType.Correction
                && reversedEntryTotalByOriginalId.GetValueOrDefault(ce.Id) >= ce.Amount.Centimes;

            return new SdcClientLedgerEntryDto(
                ce.Id.ToString("D"),
                ce.PartyId.ToString("D"),
                partyNames.GetValueOrDefault(ce.PartyId, "—"),
                ce.SourceLedgerEntryId.ToString("D"),
                src?.Reference ?? src?.EvidenceReference,
                ce.EntryType.ToString(),
                ce.Direction.ToString(),
                ce.Amount.Centimes,
                FormatDate(ce.OccurredOn),
                ce.RecordedAtUtc.ToUnixTimeMilliseconds(),
                ce.Reference,
                ce.Notes,
                ce.ReversesEntryId?.ToString("D"),
                isReversed,
                ce.OfficeFileId?.ToString("D"),
                ce.OfficeFileId is Guid fid ? fileRefs.GetValueOrDefault(fid) : null,
                ce.PromoterPartyId?.ToString("D"),
                ce.PromoterPartyId is Guid pid ? partyNames.GetValueOrDefault(pid) : null,
                ce.RightsHolderPartyId?.ToString("D"),
                ce.RightsHolderPartyId is Guid rhid ? partyNames.GetValueOrDefault(rhid) : null,
                ce.ProjectReference,
                ce.PropertyUnitReference);
        }).ToArray();

        var releasesByHoldId = holdReleases
            .GroupBy(r => r.HoldId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<SdcAllocationHoldReleaseDto>)g.Select(r => new SdcAllocationHoldReleaseDto(
                r.Id.ToString("D"),
                r.HoldId.ToString("D"),
                r.Amount.Centimes,
                r.Reason,
                r.ReleasedAtUtc.ToUnixTimeMilliseconds())).ToArray());

        var sdcHoldsDto = holds.Select(h =>
        {
            sdcEntryById.TryGetValue(h.Hold.SourceLedgerEntryId, out var src);
            return new SdcAllocationHoldDto(
                h.Hold.Id.ToString("D"),
                h.Hold.TreasuryAccountId.ToString("D"),
                h.Hold.SourceLedgerEntryId.ToString("D"),
                src?.Reference ?? src?.EvidenceReference,
                h.Hold.Amount.Centimes,
                h.ReleasedAmount.Centimes,
                h.RemainingAmount.Centimes,
                h.Hold.Reason,
                h.Hold.CreatedAtUtc.ToUnixTimeMilliseconds(),
                releasesByHoldId.GetValueOrDefault(h.Hold.Id, []));
        }).ToArray();

        var clientEntryById = clientEntries.ToDictionary(e => e.Id);
        var allocTotals = new Dictionary<Guid, long>();
        var paymentTotals = new Dictionary<Guid, long>();
        foreach (var ce in clientEntries)
        {
            if (ce.EntryType == SdcClientLedgerEntryType.Allocation)
            {
                allocTotals[ce.PartyId] = checked(allocTotals.GetValueOrDefault(ce.PartyId) + ce.Amount.Centimes);
            }
            else if (ce.EntryType == SdcClientLedgerEntryType.Payment)
            {
                paymentTotals[ce.PartyId] = checked(paymentTotals.GetValueOrDefault(ce.PartyId) + ce.Amount.Centimes);
            }
            else if (ce.EntryType == SdcClientLedgerEntryType.Correction
                && ce.ReversesEntryId is Guid origId
                && clientEntryById.TryGetValue(origId, out var orig))
            {
                if (orig.EntryType == SdcClientLedgerEntryType.Allocation)
                    allocTotals[ce.PartyId] = checked(allocTotals.GetValueOrDefault(ce.PartyId) - ce.Amount.Centimes);
                else if (orig.EntryType == SdcClientLedgerEntryType.Payment)
                    paymentTotals[ce.PartyId] = checked(paymentTotals.GetValueOrDefault(ce.PartyId) - ce.Amount.Centimes);
            }
        }

        var clientBalancesDto = parties
            .Where(p => allocTotals.ContainsKey(p.Id) || paymentTotals.ContainsKey(p.Id))
            .Select(p =>
            {
                var alloc = allocTotals.GetValueOrDefault(p.Id);
                var pay = paymentTotals.GetValueOrDefault(p.Id);
                return new ClientBalanceSummaryDto(
                    p.Id.ToString("D"),
                    p.DisplayName,
                    p.PartyType.ToString(),
                    checked(alloc - pay),
                    alloc,
                    pay);
            })
            .OrderByDescending(b => b.BalanceCentimes)
            .ThenBy(b => b.PartyName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var loanChequesDto = loanCheques.Select(lc =>
        {
            var orderedEvents = lc.Events.OrderBy(ev => ev.Sequence).ToArray();
            var collectedEvt = orderedEvents.LastOrDefault(ev => ev.EventType == IncomingLoanChequeEventType.Collected);
            var receivedUnixMs = orderedEvents.FirstOrDefault()?.OccurredAtUtc.ToUnixTimeMilliseconds()
                ?? lc.Cheque.ReceivedAtUtc.ToUnixTimeMilliseconds();

            return new IncomingLoanChequeDto(
                lc.Cheque.Id.ToString("D"),
                lc.Cheque.BankPartyId.ToString("D"),
                partyNames.GetValueOrDefault(lc.Cheque.BankPartyId, "—"),
                lc.Cheque.ChequeNumber,
                FormatDate(lc.Cheque.ChequeDate),
                lc.Cheque.ApprovedLoanAmount.Centimes,
                lc.Cheque.ReleasedLoanAmount.Centimes,
                lc.Cheque.ChequeAmount.Centimes,
                lc.Cheque.BorrowerPartyId.ToString("D"),
                partyNames.GetValueOrDefault(lc.Cheque.BorrowerPartyId, "—"),
                lc.Cheque.OfficeFileId.ToString("D"),
                fileRefs.GetValueOrDefault(lc.Cheque.OfficeFileId, "—"),
                lc.Cheque.PromoterPartyId?.ToString("D"),
                lc.Cheque.PromoterPartyId is Guid pid ? partyNames.GetValueOrDefault(pid) : null,
                lc.Cheque.LoanReference,
                lc.Cheque.ProjectReference,
                lc.Cheque.PropertyUnitReference,
                receivedUnixMs,
                lc.Status.ToString(),
                collectedEvt?.SdcLedgerEntryId?.ToString("D"),
                orderedEvents.Select(ev => new IncomingLoanChequeEventDto(
                    ev.Id.ToString("D"),
                    ev.ChequeId.ToString("D"),
                    ev.Sequence,
                    ev.EventType.ToString(),
                    ev.OccurredAtUtc.ToUnixTimeMilliseconds(),
                    ev.RecordedAtUtc.ToUnixTimeMilliseconds(),
                    ev.Reference,
                    ev.Notes,
                    ev.SdcLedgerEntryId?.ToString("D"))).ToArray());
        }).ToArray();

        var taxByDepositId = taxVerifications.ToDictionary(tv => tv.DepositId);
        var settlementByDepositId = settlements.ToDictionary(s => s.Settlement.DepositId);

        var depositsDto = new List<OfficeDepositDto>(deposits.Count);
        foreach (var dep in deposits)
        {
            taxByDepositId.TryGetValue(dep.Id, out var tax);
            var taxDto = tax is null
                ? null
                : new TaxVerificationDto(
                    tax.Id.ToString("D"),
                    tax.DocumentReference,
                    FormatDate(tax.DocumentDate),
                    tax.TaxOfficePartyId.ToString("D"),
                    partyNames.GetValueOrDefault(tax.TaxOfficePartyId, "—"),
                    tax.DocumentedDebtAmount.Centimes,
                    tax.Notes,
                    tax.VerifiedAtUtc.ToUnixTimeMilliseconds());

            DepositSettlementDto? settlementDto = null;
            if (settlementByDepositId.TryGetValue(dep.Id, out var settlementSnap))
            {
                var chequeDtos = new List<DepositSettlementChequeDto>(settlementSnap.Cheques.Count);
                foreach (var chSnap in settlementSnap.Cheques)
                {
                    var chEvents = settlementChequeEvents.GetValueOrDefault(
                        chSnap.Cheque.Id, Array.Empty<DepositSettlementChequeEvent>());
                    var batchEvents = settlementChequeBatchEvents.GetValueOrDefault(
                        chSnap.Cheque.Id, Array.Empty<DepositSettlementChequeBatchEvent>());
                    var statusText = chSnap.Status == DepositSettlementChequeStatus.Draft
                        ? "Prepared"
                        : chSnap.Status.ToString();
                    var isBatchConsolidated = chSnap.Status is DepositSettlementChequeStatus.ConsolidatedIntoPromoterBatch
                        or DepositSettlementChequeStatus.PaidThroughPromoterBatch;

                    chequeDtos.Add(new DepositSettlementChequeDto(
                        chSnap.Cheque.Id.ToString("D"),
                        settlementSnap.Settlement.Id.ToString("D"),
                        chSnap.Cheque.TreasuryAccountId.ToString("D"),
                        dep.AccountCode.ToString(),
                        chSnap.Cheque.PayeePartyId.ToString("D"),
                        partyNames.GetValueOrDefault(chSnap.Cheque.PayeePartyId, "—"),
                        chSnap.Cheque.ChequeType.ToString(),
                        chSnap.Cheque.Amount.Centimes,
                        statusText,
                        isBatchConsolidated,
                        chSnap.PromoterPaymentBatchId?.ToString("D"),
                        chEvents.OrderBy(ev => ev.Sequence).Select(ev => new DepositSettlementChequeEventDto(
                            ev.Id.ToString("D"),
                            ev.ChequeId.ToString("D"),
                            ev.Sequence,
                            ev.EventType.ToString(),
                            ev.OccurredAtUtc.ToUnixTimeMilliseconds(),
                            ev.RecordedAtUtc.ToUnixTimeMilliseconds(),
                            ev.ChequeNumber,
                            ev.ChequeDate is DateOnly ecd ? FormatDate(ecd) : null,
                            ev.EvidenceReference,
                            ev.Notes,
                            ev.TreasuryLedgerEntryId?.ToString("D"))).ToArray(),
                        batchEvents.OrderBy(be => be.Sequence).Select(be => new DepositSettlementChequeBatchEventDto(
                            be.Id.ToString("D"),
                            be.ChequeId.ToString("D"),
                            be.Sequence,
                            be.EventType.ToString(),
                            be.OccurredAtUtc.ToUnixTimeMilliseconds(),
                            be.PromoterPaymentBatchId.ToString("D"),
                            be.PromoterPaymentBatchLineId.ToString("D"),
                            be.PromoterPaymentChequeId?.ToString("D"),
                            be.EvidenceReference)).ToArray()));
                }

                settlementDto = new DepositSettlementDto(
                    settlementSnap.Settlement.Id.ToString("D"),
                    settlementSnap.Settlement.OriginalAmount.Centimes,
                    settlementSnap.Settlement.TaxAmount.Centimes,
                    settlementSnap.Settlement.NetAmount.Centimes,
                    settlementSnap.Settlement.CreatedAtUtc.ToUnixTimeMilliseconds(),
                    chequeDtos);
            }

            var depAccountId = dep.AccountCode == TreasuryAccountCode.OPN ? opnAccountId : sdcAccountId;
            depositsDto.Add(new OfficeDepositDto(
                dep.Id.ToString("D"),
                depAccountId.ToString("D"),
                dep.AccountCode.ToString(),
                dep.OfficeFileId.ToString("D"),
                fileRefs.GetValueOrDefault(dep.OfficeFileId, "—"),
                dep.DepositorPartyId.ToString("D"),
                partyNames.GetValueOrDefault(dep.DepositorPartyId, "—"),
                dep.RightsHolderPartyId.ToString("D"),
                partyNames.GetValueOrDefault(dep.RightsHolderPartyId, "—"),
                dep.BeneficiaryPartyId?.ToString("D"),
                dep.BeneficiaryPartyId is Guid bid ? partyNames.GetValueOrDefault(bid) : null,
                dep.OriginalAmount.Centimes,
                FormatDate(dep.OccurredOn),
                dep.Reference,
                dep.Notes,
                dep.SourceLedgerEntryId?.ToString("D"),
                dep.Status.ToString(),
                dep.CreatedAtUtc.ToUnixTimeMilliseconds(),
                taxDto,
                settlementDto));
        }

        var chequeByBatchId = promoterChequeLifecycles.ToDictionary(c => c.Cheque.BatchId);
        var promoterBatchesDto = promoterBatches.Select(b =>
        {
            chequeByBatchId.TryGetValue(b.Id, out var chLife);
            var batchIdStr = b.Id.ToString("D");
            return new PromoterBatchDto(
                batchIdStr,
                b.PromoterPartyId.ToString("D"),
                b.PromoterName,
                sdcAccountId.ToString("D"),
                FormatDate(b.PeriodStart),
                FormatDate(b.PeriodEnd),
                b.Status.ToString(),
                b.TotalAmountCentimes,
                b.CreatedAtUtc.ToUnixTimeMilliseconds(),
                b.ApprovedAtUtc?.ToUnixTimeMilliseconds(),
                b.Lines.Select(line => MapPromoterBatchLine(line, batchIdStr, fileIdByRef)).ToArray(),
                chLife is null ? null : MapPromoterCheque(chLife));
        }).ToArray();

        var filesDto = files.Select(f => new OfficeFileDto(
            f.Id.ToString("D"),
            f.Reference,
            f.Title,
            FormatDate(f.OpenedOn),
            f.Status.ToString(),
            new DateTimeOffset(f.OpenedOn.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeMilliseconds())).ToArray();

        var movementsDto = movements.Select(m => new CashMovementDto(
            m.Id.ToString("D"),
            m.OfficeFileId.ToString("D"),
            m.OfficeFileReference,
            m.Kind == MovementKind.Receipt ? "Receipt" : "Disbursement",
            m.PaymentMethod.ToString(),
            m.FundPool == FundPool.Office ? "OfficeOwn" : "ClientHeld",
            m.SettlementStatus.ToString(),
            m.SettlementNote,
            m.SettledAtUtc?.ToUnixTimeMilliseconds(),
            m.Reference,
            m.Notes,
            m.Amount.Centimes,
            FormatDate(m.OccurredOn),
            m.RecordedAtUtc.ToUnixTimeMilliseconds())).ToArray();

        var legacyPartiesDto = legacyParties.Select(lp => new OfficePartyDto(
            lp.Id.ToString("D"),
            lp.OfficeFileId.ToString("D"),
            lp.OfficeFileReference,
            lp.FullName,
            lp.Role.ToString(),
            lp.CreatedAtUtc.ToUnixTimeMilliseconds())).ToArray();

        var kpisDto = new WorkspaceKpisDto(
            TotalFiles: baseDashboard.TotalFiles,
            OpenFiles: baseDashboard.OpenFiles,
            TotalMovements: opnEntries.Count + sdcEntries.Count + baseDashboard.TotalMovements);

        var officeProfile = await runtime.OfficeProfiles.GetAsync(cancellationToken);
        var officeProfileDto = officeProfile is null
            ? new OfficeProfileDto(
                string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, 0L)
            : new OfficeProfileDto(
                officeProfile.OfficeName,
                officeProfile.NotaryName,
                officeProfile.Address,
                officeProfile.Wilaya,
                officeProfile.TaxId,
                officeProfile.UpdatedAtUtcUnixMs);

        return new WorkspaceSnapshotDto(
            Kpis: kpisDto,
            Accounts: accountsDto,
            OpnLedgerEntries: opnEntriesDto,
            SdcLedgerEntries: sdcEntriesDto,
            Statements: statementsDto,
            Parties: partiesDto,
            PartyFileRoles: partyFileRolesDto,
            SdcSourceReceipts: sdcSourceReceiptsDto,
            SdcAllocationHolds: sdcHoldsDto,
            SdcClientEntries: sdcClientEntriesDto,
            ClientBalances: clientBalancesDto,
            IncomingLoanCheques: loanChequesDto,
            OfficeDeposits: depositsDto,
            PromoterBatches: promoterBatchesDto,
            OfficeFiles: filesDto,
            CashMovements: movementsDto,
            OfficeParties: legacyPartiesDto,
            OfficeProfile: officeProfileDto);
    }

    public static PromoterEligibilityResultDto MapEligibility(PromoterPaymentEligibilityResult result)
    {
        var eligible = result.EligibleCandidates.Select(c =>
        {
            var isDepositNet = c.SourceType == PromoterPaymentCandidateSourceType.DepositNet;
            var key = (isDepositNet ? "depnet:" : "alloc:") + c.Id.ToString("D");
            return new PromoterEligibleItemDto(
                CandidateKey: key,
                SourceType: c.SourceType.ToString(),
                AllocationEntryId: isDepositNet ? null : c.Id.ToString("D"),
                DepositId: c.DepositId?.ToString("D"),
                SettlementChequeId: c.SettlementChequeId?.ToString("D"),
                SourceLedgerEntryId: c.SourceLedgerEntryId?.ToString("D") ?? string.Empty,
                ClientPartyId: c.ClientPartyId?.ToString("D"),
                ClientName: c.ClientName,
                OfficeFileId: c.OfficeFileId.ToString("D"),
                OfficeFileReference: c.OfficeFileReference,
                ProjectReference: c.ProjectReference,
                PropertyUnitReference: c.PropertyUnitReference,
                SourceDate: FormatDate(c.SourceDate),
                AllocationDate: c.AllocationDate is DateOnly ad ? FormatDate(ad) : null,
                SourceReference: c.SourceReference,
                FundingReference: c.FundingReference,
                FundingPartyName: c.FundingPartyName,
                SourceAmountCentimes: c.SourceAmount.Centimes,
                OriginalAllocatedAmountCentimes: c.OriginalAllocatedAmount.Centimes,
                CorrectedAmountCentimes: c.CorrectedAmount.Centimes,
                ReservedCentimes: c.ReservedAmount.Centimes,
                AvailableAmountCentimes: c.EligibleAmount.Centimes);
        }).ToArray();

        var blocked = result.BlockedItems.Select(b => new PromoterBlockedItemDto(
            Kind: b.SourceType.ToString(),
            Reference: b.SourceReference,
            OfficeFileReference: b.OfficeFileReference,
            AmountCentimes: b.Amount.Centimes,
            Reason: b.Reason)).ToArray();

        return new PromoterEligibilityResultDto(
            PromoterPartyId: result.PromoterPartyId.ToString("D"),
            PromoterName: result.PromoterName,
            PeriodStart: FormatDate(result.PeriodStart),
            PeriodEnd: FormatDate(result.PeriodEnd),
            EligibleItems: eligible,
            BlockedItems: blocked,
            TotalEligibleCentimes: result.TotalEligibleAmount.Centimes);
    }

    public static async Task<PromoterReportSnapshotDto> BuildReportDtoAsync(
        UnlockedWorkspaceRuntime runtime,
        PromoterPaymentReportSnapshot report,
        CancellationToken cancellationToken = default)
    {
        var files = await runtime.Workspace.GetFilesAsync(cancellationToken);
        var fileIdByRef = files.ToDictionary(f => f.Reference, f => f.Id.ToString("D"), StringComparer.OrdinalIgnoreCase);
        var lifecycle = await runtime.PromoterCheques.GetLifecycleAsync(report.BatchId, cancellationToken)
            ?? throw new InvalidOperationException("شيك دفعة المرقي غير موجود لبناء التقرير.");
        var batchIdStr = report.BatchId.ToString("D");
        var linesDto = report.Lines.Select(l => MapPromoterBatchLine(l, batchIdStr, fileIdByRef)).ToArray();
        var accountName = string.Equals(report.TreasuryAccountCode, "SDC", StringComparison.OrdinalIgnoreCase)
            ? "حساب ودائع وأموال الزبائن (SDC)"
            : $"حساب الخزينة ({report.TreasuryAccountCode})";

        return new PromoterReportSnapshotDto(
            BatchId: batchIdStr,
            PromoterName: report.PromoterName,
            TreasuryAccountName: accountName,
            PeriodStart: FormatDate(report.PeriodStart),
            PeriodEnd: FormatDate(report.PeriodEnd),
            ApprovedAtUtcUnixMs: report.ApprovedAtUtc.ToUnixTimeMilliseconds(),
            ChequeNumber: report.Cheque.ChequeNumber,
            ChequeDate: FormatDate(report.Cheque.ChequeDate),
            ChequeStatus: lifecycle.Status.ToString(),
            TotalAmountCentimes: report.TotalAmountCentimes,
            IncludedLineCount: linesDto.Length,
            IncludedLines: linesDto);
    }

    private static PromoterBatchLineDto MapPromoterBatchLine(
        PromoterPaymentBatchLineSnapshot line,
        string batchId,
        IReadOnlyDictionary<string, string> fileIdByRef) =>
        new(
            Id: line.Id.ToString("D"),
            BatchId: batchId,
            LineKind: line.SourceType == PromoterPaymentCandidateSourceType.DepositNet ? "DepositNet" : "Allocation",
            AllocationEntryId: line.AllocationEntryId?.ToString("D"),
            DepositId: line.DepositId?.ToString("D"),
            SettlementChequeId: line.SettlementChequeId?.ToString("D"),
            SourceLedgerEntryId: line.SourceLedgerEntryId.ToString("D"),
            ClientName: line.ClientName,
            OfficeFileId: fileIdByRef.GetValueOrDefault(line.OfficeFileReference, string.Empty),
            OfficeFileReference: line.OfficeFileReference,
            ProjectReference: line.ProjectReference,
            PropertyUnitReference: line.PropertyUnitReference,
            SourceDate: FormatDate(line.SourceDate),
            AllocationDate: line.AllocationDate is DateOnly ad ? FormatDate(ad) : null,
            SourceReference: line.SourceReference,
            FundingReference: line.FundingReference,
            FundingPartyName: line.FundingPartyName,
            SourceAmountCentimes: line.SourceAmountCentimes,
            OriginalAllocatedAmountCentimes: line.OriginalAllocatedAmountCentimes,
            CorrectedAmountCentimes: line.CorrectedAmountCentimes,
            ReservedBeforeDraftCentimes: line.ReservedBeforeDraftCentimes,
            AvailableAtDraftCentimes: line.AvailableAtDraftCentimes,
            ProposedAmountCentimes: line.ProposedAmountCentimes,
            CorrectedAtApprovalCentimes: line.CorrectedAtApprovalCentimes,
            ReservedAtApprovalCentimes: line.ReservedAtApprovalCentimes,
            AvailableAtApprovalCentimes: line.AvailableAtApprovalCentimes,
            Decision: line.Decision.ToString(),
            ReviewReason: line.ReviewReason);

    private static PromoterPaymentChequeDto MapPromoterCheque(PromoterPaymentChequeLifecycleSnapshot lifecycle) =>
        new(
            Id: lifecycle.Cheque.Id.ToString("D"),
            BatchId: lifecycle.Cheque.BatchId.ToString("D"),
            TreasuryAccountId: lifecycle.Cheque.TreasuryAccountId.ToString("D"),
            PayeePartyId: lifecycle.Cheque.PayeePartyId.ToString("D"),
            PayeeName: lifecycle.Cheque.PayeeName,
            ChequeNumber: lifecycle.Cheque.ChequeNumber,
            ChequeDate: FormatDate(lifecycle.Cheque.ChequeDate),
            AmountCentimes: lifecycle.Cheque.AmountCentimes,
            IssuedAtUtcUnixMs: lifecycle.Cheque.IssuedAtUtc.ToUnixTimeMilliseconds(),
            CurrentStatus: lifecycle.Status.ToString(),
            Events: lifecycle.Events.OrderBy(ev => ev.Sequence).Select(ev => new PromoterPaymentChequeEventDto(
                ev.Id.ToString("D"),
                ev.ChequeId.ToString("D"),
                ev.Sequence,
                ev.EventType.ToString(),
                ev.OccurredAtUtc.ToUnixTimeMilliseconds(),
                ev.RecordedAtUtc.ToUnixTimeMilliseconds(),
                ev.EvidenceReference,
                ev.Notes,
                ev.TreasuryLedgerEntryId?.ToString("D"))).ToArray());

    private static LedgerEntryDto MapLedgerEntry(
        LedgerEntry entry,
        string accountCode,
        IReadOnlyDictionary<Guid, (long Previous, long New)> runningBalances)
    {
        runningBalances.TryGetValue(entry.Id, out var running);
        return MapLedgerEntry(entry, accountCode, running.Previous, running.New);
    }

    /// <summary>
    /// Single ledger-entry mapping used by the snapshot window and by the
    /// server-side paged query (FIN-R05), so both surfaces format identically.
    /// Running balances are null when a filtered page has no continuous context.
    /// </summary>
    public static LedgerEntryDto MapLedgerEntry(
        LedgerEntry entry,
        string accountCode,
        long? previousBalanceCentimes,
        long? newBalanceCentimes)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return new LedgerEntryDto(
            entry.Id.ToString("D"),
            entry.TreasuryAccountId.ToString("D"),
            accountCode,
            entry.Direction.ToString(),
            entry.Amount.Centimes,
            FormatDate(entry.OccurredOn),
            entry.RecordedAtUtc.ToUnixTimeMilliseconds(),
            entry.Status.ToString(),
            entry.Reference,
            entry.EvidenceReference,
            entry.Notes,
            entry.PostedAtUtc?.ToUnixTimeMilliseconds(),
            entry.PaymentMethod?.ToString(),
            previousBalanceCentimes,
            newBalanceCentimes);
    }

    private static Task<IReadOnlyList<LedgerEntry>> LoadStatementEntriesAsync(
        UnlockedWorkspaceRuntime runtime,
        Guid accountId,
        IReadOnlyList<TreasuryStatement> statements,
        CancellationToken cancellationToken)
    {
        if (statements.Count == 0)
            return Task.FromResult<IReadOnlyList<LedgerEntry>>(Array.Empty<LedgerEntry>());

        return runtime.ReconciliationRepository.ListLedgerEntriesAsync(
            accountId,
            statements.Min(statement => statement.PeriodStart),
            statements.Max(statement => statement.PeriodEnd),
            cancellationToken);
    }

    private static Dictionary<Guid, (long Previous, long New)> ComputeRunningBalances(
        IReadOnlyList<LedgerEntry> entries, long totalPostedBalance)
    {
        // entries are in the repository's deterministic descending order. Work
        // backwards from the full posted balance so a truncated window still
        // has the correct opening balance. Pending entries do not change it.
        var result = new Dictionary<Guid, (long Previous, long New)>(entries.Count);
        var running = totalPostedBalance;
        foreach (var entry in entries)
        {
            var next = running;
            if (entry.Status == LedgerEntryStatus.Posted)
            {
                running = checked(running - (entry.Direction == LedgerDirection.Receipt
                    ? entry.Amount.Centimes
                    : -entry.Amount.Centimes));
            }

            result[entry.Id] = (running, next);
        }

        return result;
    }

    private static TreasuryStatementDto MapStatement(
        TreasuryStatement stmt,
        string accountCode,
        IReadOnlyList<TreasuryStatementLine> lines,
        IReadOnlyList<LedgerEntry> accountEntries,
        IReadOnlyDictionary<Guid, LedgerEntry> entryById)
    {
        var inPeriodEntries = accountEntries
            .Where(e => e.OccurredOn >= stmt.PeriodStart && e.OccurredOn <= stmt.PeriodEnd)
            .ToArray();

        var matchedLines = lines.Where(l => l.MatchedLedgerEntryId.HasValue).ToArray();
        var unmatchedLines = lines.Where(l => !l.MatchedLedgerEntryId.HasValue).ToArray();
        var matchedIds = matchedLines.Select(l => l.MatchedLedgerEntryId!.Value).ToHashSet();

        var postedInPeriod = inPeriodEntries.Where(e => e.Status == LedgerEntryStatus.Posted).ToArray();
        var unmatchedPosted = postedInPeriod.Where(e => !matchedIds.Contains(e.Id)).ToArray();

        var ledgerPostedMovement = postedInPeriod.Aggregate(
            0L,
            (sum, e) => checked(sum + (e.Direction == LedgerDirection.Receipt ? e.Amount.Centimes : -e.Amount.Centimes)));

        var expectedClosingCentimes = checked(stmt.OpeningBalance.Centimes + ledgerPostedMovement);
        var differenceCentimes = checked(stmt.ClosingBalance.Centimes - expectedClosingCentimes);

        return new TreasuryStatementDto(
            stmt.Id.ToString("D"),
            stmt.TreasuryAccountId.ToString("D"),
            accountCode,
            stmt.Reference,
            FormatDate(stmt.PeriodStart),
            FormatDate(stmt.PeriodEnd),
            stmt.OpeningBalance.Centimes,
            stmt.ClosingBalance.Centimes,
            stmt.RecordedAtUtc.ToUnixTimeMilliseconds(),
            lines.Select(l =>
            {
                string? matchedLabel = null;
                if (l.MatchedLedgerEntryId is Guid mid && entryById.TryGetValue(mid, out var matchedEntry))
                {
                    matchedLabel = matchedEntry.Reference
                        ?? matchedEntry.EvidenceReference
                        ?? FormatDate(matchedEntry.OccurredOn);
                }

                return new TreasuryStatementLineDto(
                    l.Id.ToString("D"),
                    l.StatementId.ToString("D"),
                    l.TreasuryAccountId.ToString("D"),
                    l.Direction.ToString(),
                    l.Amount.Centimes,
                    FormatDate(l.OccurredOn),
                    l.Reference,
                    l.Description,
                    l.MatchedLedgerEntryId?.ToString("D"),
                    matchedLabel);
            }).ToArray(),
            MatchedCount: matchedLines.Length,
            UnmatchedLineCount: unmatchedLines.Length,
            PostedInPeriodCount: postedInPeriod.Length,
            UnmatchedLedgerEntryCount: unmatchedPosted.Length,
            ExpectedClosingCentimes: expectedClosingCentimes,
            DifferenceCentimes: differenceCentimes);
    }

    private static string FormatDate(DateOnly date) =>
        date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
