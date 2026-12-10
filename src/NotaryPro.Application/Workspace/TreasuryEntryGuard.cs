using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Workspace;

/// <summary>
/// Shared policy for operational OPN/SDC entry points. The low-level ledger
/// services and repositories intentionally remain permissive for workflows
/// that need to model historical or exceptional balance states.
/// </summary>
public static class TreasuryEntryGuard
{
    /// <summary>
    /// Rejects an identical operation in the same treasury account.
    /// Matching semantics intentionally mirror the existing API policy:
    /// account scope is supplied by the caller, and reference comparison is
    /// trimmed and case-insensitive (including null/whitespace equivalence).
    /// </summary>
    public static void EnsureNoDuplicateOperation(
        IEnumerable<LedgerEntry> candidates,
        TreasuryAccountCode accountCode,
        LedgerDirection direction,
        Money amount,
        DateOnly occurredOn,
        string? reference)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        var normalizedReference = NormalizeReference(reference);
        var duplicate = candidates.FirstOrDefault(entry =>
            entry.Direction == direction
            && entry.Amount.Centimes == amount.Centimes
            && entry.OccurredOn == occurredOn
            && string.Equals(
                NormalizeReference(entry.Reference),
                normalizedReference,
                StringComparison.OrdinalIgnoreCase));

        if (duplicate is null)
            return;

        var accountLabel = accountCode == TreasuryAccountCode.OPN ? "OPN" : "SDC";
        var directionLabel = direction == LedgerDirection.Receipt ? "قبض" : "دفع";
        throw new InvalidOperationException(
            $"توجد حركة {directionLabel} مطابقة مسبقاً في حساب {accountLabel} بنفس المبلغ والتاريخ والمرجع " +
            $"(قيد {duplicate.Id:D})؛ رُفض تسجيل العملية المكررة.");
    }

    /// <summary>
    /// Rejects a disbursement that exceeds the posted balance of its own account.
    /// </summary>
    public static void EnsureDisbursementCovered(
        TreasuryAccountCode accountCode,
        Money postedBalance,
        Money amount)
    {
        if (postedBalance.Centimes >= amount.Centimes)
            return;

        var accountLabel = accountCode == TreasuryAccountCode.OPN ? "OPN" : "SDC";
        var balanceDinars = postedBalance.Centimes / 100m;
        var amountDinars = amount.Centimes / 100m;
        throw new InvalidOperationException(
            $"رصيد حساب {accountLabel} المحصل ({balanceDinars:0.##} دج) لا يكفي لترحيل دفع بمبلغ {amountDinars:0.##} دج؛ " +
            "ممنوع السالب — رُفض الترحيل.");
    }

    private static string? NormalizeReference(string? reference) =>
        string.IsNullOrWhiteSpace(reference) ? null : reference.Trim();
}
