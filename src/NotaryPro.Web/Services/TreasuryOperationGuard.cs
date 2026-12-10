using NotaryPro.Application.Workspace;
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

        TreasuryEntryGuard.EnsureNoDuplicateOperation(
            entries, accountCode, direction, amount, occurredOn, reference);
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

        TreasuryEntryGuard.EnsureDisbursementCovered(accountCode, balance, amount);
    }
}
