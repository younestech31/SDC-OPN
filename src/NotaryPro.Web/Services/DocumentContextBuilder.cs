using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Web.Documents;

namespace NotaryPro.Web.Services;

/// <summary>
/// Builds the server-side data context for each document kind. Templates only
/// format — every value (Arabic labels, formatted amounts, dates) is resolved
/// here from the live workspace so any template can pair with any context.
/// </summary>
public static class DocumentContextBuilder
{
    public static async Task<DocumentBuildPayload> BuildRichAsync(
        UnlockedWorkspaceRuntime runtime,
        string documentType,
        Guid? targetId,
        string? accountCode,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        var normType = documentType.Trim().ToLowerInvariant();
        var context = await BuildAsync(runtime, normType, targetId, accountCode, cancellationToken);
        var office = await runtime.OfficeProfiles.GetAsync(cancellationToken);

        string? sourceEntityType = null;
        Guid? sourceEntityId = targetId;
        int rowCount = 0;
        PromoterPaymentBatchStatus? batchStatus = null;
        long batchTotalCentimes = 0;
        long batchIncludedSumCentimes = 0;
        string? promoterChequeNumber = null;
        OfficeDepositStatus? depositStatus = null;
        bool hasDepositSettlement = false;
        long depositOriginalCentimes = 0;
        long depositTaxCentimes = 0;
        long depositNetCentimes = 0;

        switch (normType)
        {
            case "promoter-report":
                sourceEntityType = "promoter_batch";
                if (targetId is Guid bId && bId != Guid.Empty)
                {
                    var batch = await runtime.PromoterBatches.GetAsync(bId, cancellationToken);
                    if (batch is not null)
                    {
                        batchStatus = batch.Status;
                        batchTotalCentimes = batch.TotalAmountCentimes;
                        var includedLines = batch.Lines.Where(l => l.Decision == PromoterPaymentBatchLineDecision.Included).ToList();
                        rowCount = includedLines.Count;
                        batchIncludedSumCentimes = includedLines.Sum(l => l.ProposedAmountCentimes);
                        var lifecycle = await runtime.PromoterCheques.GetLifecycleAsync(bId, cancellationToken);
                        if (lifecycle is not null)
                        {
                            promoterChequeNumber = lifecycle.Cheque.ChequeNumber;
                        }
                    }
                }
                break;

            case "deposit-notice":
                sourceEntityType = "deposit";
                if (targetId is Guid dId && dId != Guid.Empty)
                {
                    var deposit = await runtime.OfficeDeposits.GetAsync(dId, cancellationToken);
                    if (deposit is not null)
                    {
                        depositStatus = deposit.Status;
                        depositOriginalCentimes = deposit.OriginalAmount.Centimes;
                    }
                    var settlements = await runtime.DepositSettlements.ListAsync(cancellationToken);
                    var settlement = settlements.FirstOrDefault(s => s.Settlement.DepositId == dId);
                    if (settlement is not null)
                    {
                        hasDepositSettlement = true;
                        depositTaxCentimes = settlement.Settlement.TaxAmount.Centimes;
                        depositNetCentimes = settlement.Settlement.NetAmount.Centimes;
                    }
                }
                break;

            case "client-statement":
            case "balance-letter":
                sourceEntityType = "party";
                if (context.TryGetValue("entries", out var cEntries) && cEntries is System.Collections.IEnumerable list)
                {
                    foreach (var _ in list) rowCount++;
                }
                break;

            case "file-statement":
                sourceEntityType = "file";
                if (context.TryGetValue("entries", out var fEntries) && fEntries is System.Collections.IEnumerable fList)
                {
                    foreach (var _ in fList) rowCount++;
                }
                break;

            case "treasury-statement":
                sourceEntityType = "treasury_account";
                if (context.TryGetValue("entries", out var tEntries) && tEntries is System.Collections.IEnumerable tList)
                {
                    foreach (var _ in tList) rowCount++;
                }
                break;
        }

        return new DocumentBuildPayload(
            DocumentType: normType,
            Context: context,
            OfficeName: office?.OfficeName,
            OfficeNotary: office?.NotaryName,
            SourceEntityType: sourceEntityType,
            SourceEntityId: sourceEntityId,
            AccountCode: accountCode,
            RowCount: rowCount,
            BatchStatus: batchStatus,
            BatchTotalCentimes: batchTotalCentimes,
            BatchIncludedSumCentimes: batchIncludedSumCentimes,
            PromoterChequeNumber: promoterChequeNumber,
            DepositStatus: depositStatus,
            HasDepositSettlement: hasDepositSettlement,
            DepositOriginalCentimes: depositOriginalCentimes,
            DepositTaxCentimes: depositTaxCentimes,
            DepositNetCentimes: depositNetCentimes);
    }

    public static async Task<IReadOnlyDictionary<string, object?>> BuildAsync(
        UnlockedWorkspaceRuntime runtime,
        string contextType,
        Guid? targetId,
        string? accountCode,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        if (string.IsNullOrWhiteSpace(contextType))
            throw new ArgumentException("نوع الوثيقة مطلوب.", nameof(contextType));

        var now = runtime.Clock.UtcNow;
        var office = await runtime.OfficeProfiles.GetAsync(cancellationToken);
        var root = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["office"] = D(
                ("name", string.IsNullOrWhiteSpace(office?.OfficeName) ? "مكتب التوثيق" : office.OfficeName),
                ("notary", office?.NotaryName ?? string.Empty),
                ("wilaya", office?.Wilaya ?? string.Empty),
                ("taxId", office?.TaxId ?? string.Empty),
                ("address", office?.Address ?? string.Empty)),
            ["generatedOn"] = now.UtcDateTime.ToString("dd/MM/yyyy"),
            ["generatedAt"] = now.UtcDateTime.ToString("dd/MM/yyyy HH:mm") + " UTC"
        };

        switch (contextType.Trim().ToLowerInvariant())
        {
            case "client-statement":
                RequireTarget(targetId, contextType);
                await AttachClientStatementAsync(runtime, root, targetId!.Value, partyOnly: false, cancellationToken);
                return root;

            case "balance-letter":
                RequireTarget(targetId, contextType);
                await AttachClientStatementAsync(runtime, root, targetId!.Value, partyOnly: true, cancellationToken);
                return root;

            case "file-statement":
                RequireTarget(targetId, contextType);
                await AttachFileStatementAsync(runtime, root, targetId!.Value, cancellationToken);
                return root;

            case "treasury-statement":
                await AttachTreasuryStatementAsync(runtime, root, accountCode, cancellationToken);
                return root;

            case "promoter-report":
                RequireTarget(targetId, contextType);
                await AttachPromoterReportAsync(runtime, root, targetId!.Value, cancellationToken);
                return root;

            case "deposit-notice":
                RequireTarget(targetId, contextType);
                await AttachDepositNoticeAsync(runtime, root, targetId!.Value, cancellationToken);
                return root;

            default:
                throw new ArgumentException(
                    $"نوع وثيقة غير معروف: {contextType}. الأنواع المتاحة: client-statement, file-statement, treasury-statement, balance-letter, promoter-report, deposit-notice.",
                    nameof(contextType));
        }
    }

    private static void RequireTarget(Guid? targetId, string contextType)
    {
        if (targetId is null || targetId == Guid.Empty)
            throw new ArgumentException($"معرّف الهدف مطلوب لنوع الوثيقة {contextType}.");
    }

    private static async Task AttachClientStatementAsync(
        UnlockedWorkspaceRuntime runtime,
        Dictionary<string, object?> root,
        Guid partyId,
        bool partyOnly,
        CancellationToken cancellationToken)
    {
        var parties = await runtime.ClientSubledgerRepository.ListPartiesAsync(cancellationToken);
        var party = parties.FirstOrDefault(p => p.Id == partyId)
            ?? throw new InvalidOperationException("الزبون غير موجود.");
        var files = await runtime.Workspace.GetFilesAsync(cancellationToken);
        var fileRefs = files.ToDictionary(f => f.Id, f => f.Reference);

        root["party"] = D(
            ("name", party.DisplayName),
            ("type", party.PartyType == PartyType.Individual ? "فرد" : "منظمة"));

        if (partyOnly)
        {
            var totalsOnly = await ComputeClientTotalsAsync(runtime, partyId, cancellationToken);
            root["totals"] = totalsOnly;
            return;
        }

        var lines = await runtime.ClientSubledger.GetClientLedgerAsync(partyId, cancellationToken);
        var ordered = lines
            .OrderBy(l => l.Entry.OccurredOn)
            .ThenBy(l => l.Entry.RecordedAtUtc)
            .ToList();

        var entries = new List<object?>();
        var index = 1;
        foreach (var line in ordered)
        {
            entries.Add(D(
                ("index", index),
                ("date", line.Entry.OccurredOn.ToString("dd/MM/yyyy")),
                ("type", EntryTypeLabel(line.Entry.EntryType)),
                ("amount", NotificationEngine.FormatCentimes(line.Entry.Amount.Centimes)),
                ("reference", line.Entry.Reference ?? "—"),
                ("file", line.Entry.OfficeFileId is Guid fid && fileRefs.TryGetValue(fid, out var fr) ? fr : "—"),
                ("notes", line.Entry.Notes ?? string.Empty)));
            index++;
        }

        root["entries"] = entries;
        root["totals"] = await ComputeClientTotalsAsync(runtime, partyId, cancellationToken);
    }

    private static async Task<Dictionary<string, object?>> ComputeClientTotalsAsync(
        UnlockedWorkspaceRuntime runtime,
        Guid partyId,
        CancellationToken cancellationToken)
    {
        var entries = await runtime.ClientSubledger.ListAllClientLedgerEntriesAsync(cancellationToken);
        long allocations = 0;
        long payments = 0;
        long corrections = 0;
        foreach (var entry in entries.Where(e => e.PartyId == partyId))
        {
            switch (entry.EntryType)
            {
                case SdcClientLedgerEntryType.Allocation:
                    allocations += entry.Amount.Centimes;
                    break;
                case SdcClientLedgerEntryType.Payment:
                    payments += entry.Amount.Centimes;
                    break;
                default:
                    corrections += entry.Amount.Centimes;
                    break;
            }
        }

        return D(
            ("allocations", NotificationEngine.FormatCentimes(allocations)),
            ("payments", NotificationEngine.FormatCentimes(payments)),
            ("corrections", NotificationEngine.FormatCentimes(corrections)),
            ("balance", NotificationEngine.FormatCentimes(allocations - payments)));
    }

    private static async Task AttachFileStatementAsync(
        UnlockedWorkspaceRuntime runtime,
        Dictionary<string, object?> root,
        Guid fileId,
        CancellationToken cancellationToken)
    {
        var files = await runtime.Workspace.GetFilesAsync(cancellationToken);
        var file = files.FirstOrDefault(f => f.Id == fileId)
            ?? throw new InvalidOperationException("ملف التوثيق غير موجود.");
        var parties = await runtime.ClientSubledgerRepository.ListPartiesAsync(cancellationToken);
        var partyNames = parties.ToDictionary(p => p.Id, p => p.DisplayName);

        root["file"] = D(
            ("reference", file.Reference),
            ("title", file.Title),
            ("openedOn", file.OpenedOn.ToString("dd/MM/yyyy")),
            ("status", FileStatusLabel(file.Status)));

        var allEntries = await runtime.ClientSubledger.ListAllClientLedgerEntriesAsync(cancellationToken);
        var ordered = allEntries
            .Where(e => e.OfficeFileId == fileId)
            .OrderBy(e => e.OccurredOn)
            .ThenBy(e => e.RecordedAtUtc)
            .ToList();

        var entries = new List<object?>();
        var index = 1;
        long allocations = 0;
        long payments = 0;
        foreach (var entry in ordered)
        {
            if (entry.EntryType == SdcClientLedgerEntryType.Allocation)
                allocations += entry.Amount.Centimes;
            else if (entry.EntryType == SdcClientLedgerEntryType.Payment)
                payments += entry.Amount.Centimes;

            entries.Add(D(
                ("index", index),
                ("date", entry.OccurredOn.ToString("dd/MM/yyyy")),
                ("party", partyNames.TryGetValue(entry.PartyId, out var name) ? name : "—"),
                ("type", EntryTypeLabel(entry.EntryType)),
                ("amount", NotificationEngine.FormatCentimes(entry.Amount.Centimes)),
                ("reference", entry.Reference ?? "—")));
            index++;
        }

        root["entries"] = entries;
        root["totals"] = D(
            ("allocations", NotificationEngine.FormatCentimes(allocations)),
            ("payments", NotificationEngine.FormatCentimes(payments)),
            ("balance", NotificationEngine.FormatCentimes(allocations - payments)));
    }

    private static async Task AttachTreasuryStatementAsync(
        UnlockedWorkspaceRuntime runtime,
        Dictionary<string, object?> root,
        string? accountCode,
        CancellationToken cancellationToken)
    {
        var normalized = string.Equals(accountCode, "SDC", StringComparison.OrdinalIgnoreCase)
            ? TreasuryAccountCode.SDC
            : TreasuryAccountCode.OPN;
        var label = normalized == TreasuryAccountCode.OPN ? "OPN — حساب المكتب" : "SDC — حساب الزبائن";
        var balance = normalized == TreasuryAccountCode.OPN
            ? await runtime.OpnLedger.GetPostedBalanceAsync(cancellationToken)
            : await runtime.SdcLedger.GetPostedBalanceAsync(cancellationToken);
        var recent = normalized == TreasuryAccountCode.OPN
            ? await runtime.OpnLedger.ListRecentAsync(500, cancellationToken)
            : await runtime.SdcLedger.ListRecentAsync(500, cancellationToken);

        root["account"] = D(
            ("code", normalized.ToString()),
            ("label", label),
            ("balance", NotificationEngine.FormatCentimes(balance.Centimes)));

        var posted = recent
            .Where(e => e.Status == LedgerEntryStatus.Posted)
            .OrderBy(e => e.OccurredOn)
            .ThenBy(e => e.RecordedAtUtc)
            .ToList();

        var entries = new List<object?>();
        long running = 0;
        var index = 1;
        foreach (var entry in posted)
        {
            running += entry.Direction == LedgerDirection.Receipt ? entry.Amount.Centimes : -entry.Amount.Centimes;
            entries.Add(D(
                ("index", index),
                ("date", entry.OccurredOn.ToString("dd/MM/yyyy")),
                ("direction", entry.Direction == LedgerDirection.Receipt ? "قبض" : "صرف"),
                ("amount", NotificationEngine.FormatCentimes(entry.Amount.Centimes)),
                ("balance", NotificationEngine.FormatCentimes(running)),
                ("paymentMethod", entry.PaymentMethod?.ToString() ?? "—"),
                ("reference", entry.Reference ?? "—"),
                ("evidence", entry.EvidenceReference ?? "—")));
            index++;
        }

        root["entries"] = entries;
    }

    private static async Task AttachPromoterReportAsync(
        UnlockedWorkspaceRuntime runtime,
        Dictionary<string, object?> root,
        Guid batchId,
        CancellationToken cancellationToken)
    {
        var batch = await runtime.PromoterBatches.GetAsync(batchId, cancellationToken)
            ?? throw new InvalidOperationException("دفعة المرقي غير موجودة.");
        var lifecycle = await runtime.PromoterCheques.GetLifecycleAsync(batchId, cancellationToken);

        root["batch"] = D(
            ("promoter", batch.PromoterName),
            ("period", $"{batch.PeriodStart:dd/MM/yyyy} — {batch.PeriodEnd:dd/MM/yyyy}"),
            ("status", BatchStatusLabel(batch.Status)),
            ("total", NotificationEngine.FormatCentimes(batch.TotalAmountCentimes)));

        var lines = new List<object?>();
        var index = 1;
        foreach (var line in batch.Lines.Where(l => l.Decision == PromoterPaymentBatchLineDecision.Included))
        {
            lines.Add(D(
                ("index", index),
                ("file", line.OfficeFileReference),
                ("client", line.ClientName ?? "—"),
                ("source", line.SourceReference),
                ("date", line.SourceDate.ToString("dd/MM/yyyy")),
                ("amount", NotificationEngine.FormatCentimes(line.ProposedAmountCentimes))));
            index++;
        }

        root["lines"] = lines;
        root["cheque"] = lifecycle is null
            ? D(("number", "لم يُصدر"), ("date", "—"), ("status", "—"))
            : D(
                ("number", lifecycle.Cheque.ChequeNumber),
                ("date", lifecycle.Cheque.ChequeDate.ToString("dd/MM/yyyy")),
                ("status", PromoterChequeStatusLabel(lifecycle.Status)));
    }

    private static async Task AttachDepositNoticeAsync(
        UnlockedWorkspaceRuntime runtime,
        Dictionary<string, object?> root,
        Guid depositId,
        CancellationToken cancellationToken)
    {
        var deposit = await runtime.OfficeDeposits.GetAsync(depositId, cancellationToken)
            ?? throw new InvalidOperationException("الوديعة غير موجودة.");
        var files = await runtime.Workspace.GetFilesAsync(cancellationToken);
        var fileRef = files.FirstOrDefault(f => f.Id == deposit.OfficeFileId)?.Reference ?? "—";
        var parties = await runtime.ClientSubledgerRepository.ListPartiesAsync(cancellationToken);
        var depositor = parties.FirstOrDefault(p => p.Id == deposit.DepositorPartyId)?.DisplayName ?? "—";

        var settlements = await runtime.DepositSettlements.ListAsync(cancellationToken);
        var settlement = settlements.FirstOrDefault(s => s.Settlement.DepositId == depositId);

        root["deposit"] = D(
            ("reference", deposit.Reference),
            ("file", fileRef),
            ("depositor", depositor),
            ("original", NotificationEngine.FormatCentimes(deposit.OriginalAmount.Centimes)),
            ("tax", NotificationEngine.FormatCentimes(settlement?.Settlement.TaxAmount.Centimes ?? 0)),
            ("net", NotificationEngine.FormatCentimes(settlement?.Settlement.NetAmount.Centimes ?? 0)),
            ("status", DepositStatusLabel(deposit.Status)));
    }

    private static Dictionary<string, object?> D(params (string Key, object? Value)[] pairs)
    {
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, value) in pairs)
            dict[key] = value;
        return dict;
    }

    private static string EntryTypeLabel(SdcClientLedgerEntryType type) => type switch
    {
        SdcClientLedgerEntryType.Allocation => "تخصيص",
        SdcClientLedgerEntryType.Payment => "دفعة",
        _ => "تصحيح عكسي"
    };

    private static string FileStatusLabel(OfficeFileStatus status) => status switch
    {
        OfficeFileStatus.Open => "مفتوح",
        OfficeFileStatus.Closed => "مغلق",
        _ => "مؤرشف"
    };

    private static string DepositStatusLabel(OfficeDepositStatus status) => status switch
    {
        OfficeDepositStatus.PendingTaxVerification => "في انتظار التحقق الجبائي",
        OfficeDepositStatus.TaxVerified => "موثّقة جبائياً",
        OfficeDepositStatus.SettlementPrepared => "تحضير التسوية",
        OfficeDepositStatus.Settled => "مسوّاة",
        _ => "ملغاة"
    };

    private static string BatchStatusLabel(PromoterPaymentBatchStatus status) => status switch
    {
        PromoterPaymentBatchStatus.Draft => "مسودة",
        PromoterPaymentBatchStatus.Approved => "معتمدة",
        _ => "ملغاة"
    };

    private static string PromoterChequeStatusLabel(PromoterPaymentChequeStatus status) => status switch
    {
        PromoterPaymentChequeStatus.Issued => "صادرة",
        PromoterPaymentChequeStatus.Delivered => "مُسلّمة",
        PromoterPaymentChequeStatus.Cleared => "محصّلة",
        PromoterPaymentChequeStatus.Returned => "مرتجعة",
        PromoterPaymentChequeStatus.Rejected => "مرفوضة",
        _ => "ملغاة"
    };
}
