using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Web.Services;

/// <summary>
/// Operational treasury controls enforced at the API surface only:
/// duplicate-operation prevention at registration and overdraft prevention
/// before posting a disbursement. The low-level ledger services stay unchanged
/// so their existing unit tests keep passing.
/// </summary>
public static class TreasuryOperationGuard
{
    /// <summary>
    /// Rejects registering an operation identical to an existing one
    /// (account + direction + amount + date + normalized reference).
    /// </summary>
    public static async Task EnsureNoDuplicateOperationAsync(
        UnlockedWorkspaceRuntime runtime,
        TreasuryAccountCode accountCode,
        LedgerDirection direction,
        Money amount,
        DateOnly occurredOn,
        string? reference,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runtime);

        // Query all candidates for this account/date/amount/direction, not a
        // recent display window. Reference normalization remains workflow policy.
        var entries = accountCode == TreasuryAccountCode.OPN
            ? await runtime.OpnLedgerRepository.ListByDirectionAmountAndDateAsync(direction, amount, occurredOn, cancellationToken)
            : await runtime.SdcLedgerRepository.ListByDirectionAmountAndDateAsync(direction, amount, occurredOn, cancellationToken);

        var normalizedReference = string.IsNullOrWhiteSpace(reference)
            ? null
            : reference.Trim();

        var duplicate = entries.FirstOrDefault(entry =>
            entry.Direction == direction
            && entry.Amount.Centimes == amount.Centimes
            && entry.OccurredOn == occurredOn
            && string.Equals(
                string.IsNullOrWhiteSpace(entry.Reference) ? null : entry.Reference.Trim(),
                normalizedReference,
                StringComparison.OrdinalIgnoreCase));

        if (duplicate is not null)
        {
            var accountLabel = accountCode == TreasuryAccountCode.OPN ? "OPN" : "SDC";
            var directionLabel = direction == LedgerDirection.Receipt ? "قبض" : "دفع";
            throw new InvalidOperationException(
                $"توجد حركة {directionLabel} مطابقة مسبقاً في حساب {accountLabel} بنفس المبلغ والتاريخ والمرجع " +
                $"(قيد {duplicate.Id:D})؛ رُفض تسجيل العملية المكررة.");
        }
    }

    /// <summary>
    /// Rejects posting a disbursement that would overdraw the posted balance.
    /// </summary>
    public static async Task EnsureDisbursementCoveredAsync(
        UnlockedWorkspaceRuntime runtime,
        TreasuryAccountCode accountCode,
        Money amount,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runtime);

        var balance = accountCode == TreasuryAccountCode.OPN
            ? await runtime.OpnLedger.GetPostedBalanceAsync(cancellationToken)
            : await runtime.SdcLedger.GetPostedBalanceAsync(cancellationToken);

        if (balance.Centimes < amount.Centimes)
        {
            var accountLabel = accountCode == TreasuryAccountCode.OPN ? "OPN" : "SDC";
            var balanceDinars = balance.Centimes / 100m;
            var amountDinars = amount.Centimes / 100m;
            throw new InvalidOperationException(
                $"رصيد حساب {accountLabel} المحصل ({balanceDinars:0.##} دج) لا يكفي لترحيل دفع بمبلغ {amountDinars:0.##} دج؛ " +
                "ممنوع السالب — رُفض الترحيل.");
        }
    }
}
