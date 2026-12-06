using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Web.Services;

/// <summary>
/// Computes the currently active operational notifications from live workspace
/// data. Rules are pure reads — the engine never mutates business state; the
/// repository reconciles the stored list against the returned active set.
/// </summary>
public static class NotificationEngine
{
    private const long LowBalanceThresholdCentimes = 500_000; // 5 000,00 دج
    private const int UnsettledDepositDays = 7;
    private const int ReadyToSettleDays = 3;

    public static async Task<IReadOnlyList<NotificationData>> ComputeActiveAsync(
        UnlockedWorkspaceRuntime runtime,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runtime);

        var now = runtime.Clock.UtcNow;
        var nowMs = now.ToUnixTimeMilliseconds();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var active = new List<NotificationData>();

        // 1) Treasury balances: negative = critical, near-zero = warning.
        await AppendBalanceNotificationsAsync(runtime, TreasuryAccountCode.OPN, nowMs, active, cancellationToken);
        await AppendBalanceNotificationsAsync(runtime, TreasuryAccountCode.SDC, nowMs, active, cancellationToken);

        // 2) Office deposits awaiting settlement / tax verification.
        var deposits = await runtime.OfficeDeposits.ListAsync(cancellationToken);
        // Read verification timestamps in one query: readiness is measured from
        // verification, not from the earlier deposit date.
        var verificationDates = (await runtime.TaxVerifications.ListAsync(cancellationToken))
            .ToDictionary(item => item.DepositId, item => DateOnly.FromDateTime(item.VerifiedAtUtc.UtcDateTime));
        foreach (var deposit in deposits)
        {
            if (deposit.Status is OfficeDepositStatus.Settled or OfficeDepositStatus.Cancelled)
                continue;

            var ageDays = today.DayNumber - deposit.OccurredOn.DayNumber;
            var verifiedAgeDays = verificationDates.TryGetValue(deposit.Id, out var verifiedOn)
                ? today.DayNumber - verifiedOn.DayNumber
                : (int?)null;
            if (deposit.Status == OfficeDepositStatus.TaxVerified && verifiedAgeDays >= ReadyToSettleDays)
            {
                active.Add(Make(
                    "deposit.ready",
                    "Warning",
                    "وديعة جاهزة بانتظار التسوية",
                    $"الوديعة {deposit.Reference} بمبلغ {FormatCentimes(deposit.OriginalAmount.Centimes)} دج موثّقة جبائياً منذ {verifiedAgeDays} يوماً — جهّز شيكات الضريبة والصافي.",
                    "OfficeDeposit",
                    deposit.Id.ToString("D"),
                    nowMs));
            }
            else if (ageDays >= UnsettledDepositDays)
            {
                active.Add(Make(
                    "deposit.unsettled",
                    "Warning",
                    "وديعة غير مسوّاة",
                    $"الوديعة {deposit.Reference} بمبلغ {FormatCentimes(deposit.OriginalAmount.Centimes)} دج لم تُسوَّها بعد ({ageDays} يوماً) — الحالة: {deposit.Status}.",
                    "OfficeDeposit",
                    deposit.Id.ToString("D"),
                    nowMs));
            }
        }

        // 3) Incoming loan cheques pending collection (overdue escalates).
        var parties = await runtime.ClientSubledgerRepository.ListPartiesAsync(cancellationToken);
        var partyNames = parties.ToDictionary(p => p.Id, p => p.DisplayName);
        var loanCheques = await runtime.IncomingLoanCheques.ListAsync(cancellationToken);
        foreach (var snapshot in loanCheques)
        {
            if (snapshot.Status is IncomingLoanChequeStatus.Collected
                or IncomingLoanChequeStatus.Cancelled
                or IncomingLoanChequeStatus.Rejected
                or IncomingLoanChequeStatus.Returned)
            {
                continue;
            }

            var cheque = snapshot.Cheque;
            partyNames.TryGetValue(cheque.BorrowerPartyId, out var borrower);
            borrower ??= "زبون";
            var overdue = cheque.ChequeDate < today;
            active.Add(Make(
                overdue ? "loan.cheque.overdue" : "loan.cheque.pending",
                overdue ? "Warning" : "Info",
                overdue ? "شيك قرض وارد متأخر التحصيل" : "شيك قرض وارد بانتظار التحصيل",
                overdue
                    ? $"شيك رقم {cheque.ChequeNumber} للزبون {borrower} بمبلغ {FormatCentimes(cheque.ChequeAmount.Centimes)} دج تأخر عن تاريخه ({cheque.ChequeDate:dd/MM/yyyy}) والحالة {snapshot.Status}."
                    : $"شيك رقم {cheque.ChequeNumber} للزبون {borrower} بمبلغ {FormatCentimes(cheque.ChequeAmount.Centimes)} دج — الحالة {snapshot.Status}.",
                "IncomingLoanCheque",
                cheque.Id.ToString("D"),
                nowMs));
        }

        // 4) Promoter batches approved without an issued cheque.
        var lifecycles = await runtime.PromoterCheques.ListAllLifecyclesAsync(cancellationToken);
        var batchesWithCheque = lifecycles
            .Where(item => item.Cheque is not null)
            .Select(item => item.Cheque.BatchId)
            .ToHashSet();
        var batches = await runtime.PromoterBatches.ListAsync(cancellationToken);
        foreach (var batch in batches)
        {
            if (batch.Status == PromoterPaymentBatchStatus.Approved && !batchesWithCheque.Contains(batch.Id))
            {
                active.Add(Make(
                    "promoter.batch.unissued",
                    "Warning",
                    "دفعة مرقي معتمدة بلا شيك",
                    $"دفعة {batch.PromoterName} عن الفترة {batch.PeriodStart:dd/MM/yyyy} — {batch.PeriodEnd:dd/MM/yyyy} بمبلغ {FormatCentimes(batch.TotalAmountCentimes)} دج معتمدة ولم يُصدر لها شيك بعد.",
                    "PromoterPaymentBatch",
                    batch.Id.ToString("D"),
                    nowMs));
            }
        }

        // 5) Promoter cheques still open (issued/delivered, not cleared).
        foreach (var lifecycle in lifecycles)
        {
            if (lifecycle.Status is not (PromoterPaymentChequeStatus.Issued or PromoterPaymentChequeStatus.Delivered))
                continue;
            active.Add(Make(
                "promoter.cheque.open",
                "Info",
                "شيك مرقي مفتوح",
                $"شيك رقم {lifecycle.Cheque.ChequeNumber} للمرقي {lifecycle.Cheque.PayeeName} بمبلغ {FormatCentimes(lifecycle.Cheque.AmountCentimes)} دج — الحالة {lifecycle.Status}.",
                "PromoterPaymentCheque",
                lifecycle.Cheque.Id.ToString("D"),
                nowMs));
        }

        // 6) Deposit-settlement cheques not yet cleared.
        var settlements = await runtime.DepositSettlements.ListAsync(cancellationToken);
        foreach (var settlement in settlements)
        {
            foreach (var cheque in settlement.Cheques)
            {
                if (cheque.Status is not (DepositSettlementChequeStatus.Draft
                    or DepositSettlementChequeStatus.Issued
                    or DepositSettlementChequeStatus.Delivered))
                {
                    continue;
                }

                active.Add(Make(
                    "settlement.cheque.open",
                    "Info",
                    "شيك تسوية وديعة مفتوح",
                    $"شيك {cheque.Cheque.ChequeType} بمبلغ {FormatCentimes(cheque.Cheque.Amount.Centimes)} دج — الحالة {cheque.Status}.",
                    "DepositSettlementCheque",
                    cheque.Cheque.Id.ToString("D"),
                    nowMs));
            }
        }

        // 7) Failed operations in the last 24 hours (audit-based).
        var auditEntries = await runtime.AuditLog.ListAsync(200, cancellationToken);
        var failureCutoffMs = nowMs - (24L * 60L * 60L * 1000L);
        var recentFailures = auditEntries.Count(entry =>
            entry.Outcome == "Failure" && entry.OccurredAtUtcUnixMs >= failureCutoffMs);
        if (recentFailures > 0)
        {
            active.Add(Make(
                "audit.recent-failures",
                "Warning",
                "عمليات فاشلة خلال آخر 24 ساعة",
                $"فشل {recentFailures} عملية مسجّلة في سجل التدقيق — راجع التفاصيل في وحدة الإعدادات والحماية.",
                "AuditLog",
                null,
                nowMs));
        }

        return active;
    }

    private static async Task AppendBalanceNotificationsAsync(
        UnlockedWorkspaceRuntime runtime,
        TreasuryAccountCode accountCode,
        long nowMs,
        List<NotificationData> active,
        CancellationToken cancellationToken)
    {
        var balance = accountCode == TreasuryAccountCode.OPN
            ? await runtime.OpnLedger.GetPostedBalanceAsync(cancellationToken)
            : await runtime.SdcLedger.GetPostedBalanceAsync(cancellationToken);

        var label = accountCode == TreasuryAccountCode.OPN ? "OPN (المكتب)" : "SDC (الزبائن)";
        if (balance.Centimes < 0)
        {
            active.Add(Make(
                $"treasury.negative.{accountCode}",
                "Critical",
                $"رصيد سالب في حساب {label}",
                $"الرصيد المرحّل الحالي {FormatCentimes(balance.Centimes)} دج — راجع القيود وأوقف الصرف حتى تسوية الحساب.",
                "TreasuryAccount",
                accountCode.ToString(),
                nowMs));
        }
        else if (balance.Centimes > 0 && balance.Centimes < LowBalanceThresholdCentimes)
        {
            active.Add(Make(
                $"treasury.low.{accountCode}",
                "Warning",
                $"رصيد منخفض في حساب {label}",
                $"الرصيد المرحّل الحالي {FormatCentimes(balance.Centimes)} دج — أقل من عتبة الأمان 5 000,00 دج.",
                "TreasuryAccount",
                accountCode.ToString(),
                nowMs));
        }
    }

    private static NotificationData Make(
        string kind,
        string severity,
        string title,
        string body,
        string entityType,
        string? entityId,
        long nowMs) => new(
        Guid.NewGuid(),
        kind,
        severity,
        title,
        body,
        entityType,
        entityId,
        $"{kind}:{entityId ?? "global"}",
        nowMs,
        null,
        null);

    /// <summary>Formats centimes as "1 234,56" (French-style, no currency suffix).</summary>
    internal static string FormatCentimes(long centimes)
    {
        var negative = centimes < 0;
        var abs = Math.Abs(centimes);
        var whole = (abs / 100).ToString("N0", System.Globalization.CultureInfo.InvariantCulture)
            .Replace(',', '\u00A0');
        var frac = (abs % 100).ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
        return $"{(negative ? "-" : string.Empty)}{whole},{frac}";
    }
}
