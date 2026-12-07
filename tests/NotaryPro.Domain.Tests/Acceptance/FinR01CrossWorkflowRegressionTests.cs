using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Application.Workspace.Requests;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;
using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Acceptance;

/// <summary>
/// Cross-workflow regression suite verifying financial invariants FIN-01..FIN-17
/// across OPN/SDC ledgers, loan cheques, client subledger/holds, office deposits,
/// tax &amp; settlement cheques, promoter batch consolidation, manual 1:1 bank
/// reconciliation, and integer centime overflow/boundary limits.
/// Synthetic data only (SYN- prefixes).
/// </summary>
public sealed class FinR01CrossWorkflowRegressionTests
{
    private const string Key = "Synthetic-Only-FIN-R01-Regression-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EndToEndCrossWorkflow_EnforcesOpnSdcIsolation_PostedBalances_LoanCheques_Deposits_PromoterBatches_AndReconciliation()
    {
        var root = NewRootDir("E2E");
        try
        {
            using var vault = new WorkspaceVaultManager(
                Path.Combine(root, "office.db"), Path.Combine(root, "backups"));
            var (_, runtime) = await vault.InitOrUnlockAsync(Key, requireNewDatabase: true, Ct);

            var bank = await runtime.ClientSubledger.CreateClientAsync("SYN-BNA-BANK", PartyType.Organization, null, Ct);
            var taxOffice = await runtime.ClientSubledger.CreateClientAsync("SYN-IMPOTS", PartyType.Organization, null, Ct);
            var promoter = await runtime.ClientSubledger.CreateClientAsync("SYN-PROMOTER-E2E", PartyType.Organization, null, Ct);
            var client1 = await runtime.ClientSubledger.CreateClientAsync("SYN-BUYER-01", PartyType.Individual, null, Ct);
            var client2 = await runtime.ClientSubledger.CreateClientAsync("SYN-BUYER-02", PartyType.Individual, null, Ct);
            var file1 = await runtime.Workspace.CreateFileAsync(
                new CreateOfficeFileRequest("SYN-E2E-F1", "بيع عقار 01", new DateOnly(2026, 12, 1)), Ct);
            var file2 = await runtime.Workspace.CreateFileAsync(
                new CreateOfficeFileRequest("SYN-E2E-F2", "وديعة 02", new DateOnly(2026, 12, 1)), Ct);

            // 1. FIN-01..03 & FIN-10: OPN pending disbursement never affects posted balance; overdraft guarded
            var opnRec = await runtime.OpnLedger.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(150_000m), new DateOnly(2026, 12, 1), "SYN-OPN-R1", null, Ct);
            var opnPendingDisb = await runtime.OpnLedger.RegisterPendingAsync(
                LedgerDirection.Disbursement, Money.FromDinars(200_000m), new DateOnly(2026, 12, 2), "SYN-OPN-OVER", null, Ct);

            Assert.Equal(Money.Zero, await runtime.OpnLedger.GetPostedBalanceAsync(Ct));
            await runtime.OpnLedger.PostAsync(opnRec.Id, "SYN-OPN-EV-1", Ct);
            Assert.Equal(Money.FromDinars(150_000m), await runtime.OpnLedger.GetPostedBalanceAsync(Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                TreasuryOperationGuard.EnsureDisbursementCoveredAsync(
                    runtime, TreasuryAccountCode.OPN, opnPendingDisb.Amount, Ct));
            // Confirm SDC balance stays strictly zero while OPN is 150,000 DZD
            Assert.Equal(Money.Zero, await runtime.SdcLedger.GetPostedBalanceAsync(Ct));

            // 2. FIN-13: Incoming loan cheque zero balance effect until Collected + posted SDC receipt
            var loanCheque = await runtime.IncomingLoanCheques.RegisterAsync(
                bank.Id, "SYN-LC-9901", new DateOnly(2026, 12, 1),
                Money.FromDinars(4_000_000m), Money.FromDinars(4_000_000m), Money.FromDinars(4_000_000m),
                client1.Id, file1.Id, promoter.Id, "SYN-LOAN-9901", "SYN-RES-A", "LOT-01", null, Ct);
            await runtime.IncomingLoanCheques.RecordEventAsync(loanCheque.Id, IncomingLoanChequeEventType.Deposited, "SYN-BORD-1", null, null, Ct);
            await runtime.IncomingLoanCheques.RecordEventAsync(loanCheque.Id, IncomingLoanChequeEventType.PendingCollection, "SYN-COLL-1", null, null, Ct);
            Assert.Equal(Money.Zero, await runtime.SdcLedger.GetPostedBalanceAsync(Ct));

            var loanSdcReceipt = await runtime.SdcLedger.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(4_000_000m), new DateOnly(2026, 12, 3), "SYN-SDC-LC-9901", null, Ct);
            await runtime.SdcLedger.PostAsync(loanSdcReceipt.Id, "SYN-AVIS-LC-9901", Ct);
            await runtime.IncomingLoanCheques.RecordEventAsync(
                loanCheque.Id, IncomingLoanChequeEventType.Collected, "SYN-AVIS-LC-9901", null, loanSdcReceipt.Id, Ct);

            // Duplicate collection rejected
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                runtime.IncomingLoanCheques.RecordEventAsync(
                    loanCheque.Id, IncomingLoanChequeEventType.Collected, "SYN-AVIS-DUP", null, loanSdcReceipt.Id, Ct));

            // 3. FIN-11 & FIN-12: Partial allocations + Allocation Hold blocking overallocation + release
            var hold = await runtime.ClientSubledger.HoldReceiptAsync(
                loanSdcReceipt.Id, Money.FromDinars(1_000_000m), "SYN-HOLD-RESERVE", Ct);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                runtime.ClientSubledger.AllocateReceiptAsync(
                    client1.Id, loanSdcReceipt.Id, Money.FromDinars(3_500_000m), new DateOnly(2026, 12, 4),
                    "SYN-ALLOC-EXCEEDS-HOLD", null, Ct, file1.Id, promoter.Id));

            var alloc1 = await runtime.ClientSubledger.AllocateReceiptAsync(
                client1.Id, loanSdcReceipt.Id, Money.FromDinars(3_000_000m), new DateOnly(2026, 12, 4),
                "SYN-ALLOC-VALID-1", null, Ct, file1.Id, promoter.Id);

            await runtime.ClientSubledger.ReleaseHoldAsync(hold.Id, Money.FromDinars(1_000_000m), "SYN-RELEASE-ALL", Ct);
            var totalsAfterRelease = await runtime.ClientSubledger.GetDistributionTotalsAsync(Ct);
            Assert.Equal(Money.FromDinars(1_000_000m), totalsAfterRelease.AvailableUnallocatedReceipts);

            // 4. FIN-14 & FIN-15: Deposit linked to SDC source receipt + TaxVerification + Tax & Net Settlement
            var depSource = await runtime.SdcLedger.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(2_000_000m), new DateOnly(2026, 12, 5), "SYN-SDC-DEP-SRC", null, Ct);
            await runtime.SdcLedger.PostAsync(depSource.Id, "SYN-EV-DEP-SRC", Ct);
            var deposit = await runtime.OfficeDeposits.RegisterDepositAsync(
                TreasuryAccountCode.SDC, file2.Id, client2.Id, promoter.Id, promoter.Id,
                Money.FromDinars(2_000_000m), new DateOnly(2026, 12, 5), "SYN-DEP-E2E", null, Ct, depSource.Id);

            // Cannot prepare settlement before tax verification
            await Assert.ThrowsAsync<InvalidOperationException>(() => runtime.DepositSettlements.PrepareAsync(deposit.Id, Ct));

            // Source receipt linked to deposit cannot be double-allocated to a client
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                runtime.ClientSubledger.HoldReceiptAsync(depSource.Id, Money.FromDinars(100_000m), "SYN-HOLD-DEP", Ct));

            await runtime.TaxVerifications.RegisterAsync(
                deposit.Id, "SYN-QUIT-2026-88", new DateOnly(2026, 12, 6), taxOffice.Id,
                Money.FromDinars(250_000m), null, Ct);
            var settlement = await runtime.DepositSettlements.PrepareAsync(deposit.Id, Ct);
            Assert.Equal(Money.FromDinars(2_000_000m), settlement.OriginalAmount);
            Assert.Equal(Money.FromDinars(250_000m), settlement.TaxAmount);
            Assert.Equal(Money.FromDinars(1_750_000m), settlement.NetAmount);

            // 5. FIN-16: Promoter batch consolidating both LoanAllocation (partial review 2,500,000) & DepositNet (1,750,000) = 4,250,000
            var draft = await runtime.PromoterBatches.CreateDraftAsync(
                promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10), Ct);
            Assert.Equal(2, draft.Lines.Count);
            var loanAllocLine = Assert.Single(draft.Lines, l => l.SourceType == PromoterPaymentCandidateSourceType.BankLoanAllocation);
            Assert.Single(draft.Lines, l => l.SourceType == PromoterPaymentCandidateSourceType.DepositNet);

            var reviewed = await runtime.PromoterBatches.ReviewLineAsync(
                draft.Id, loanAllocLine.Id, PromoterPaymentBatchLineDecision.Included,
                Money.FromDinars(2_500_000m).Centimes, "صرف جزئي أولي", Ct);
            var approved = await runtime.PromoterBatches.ApproveAsync(reviewed.Id, Ct);
            Assert.Equal(Money.FromDinars(4_250_000m).Centimes, approved.TotalAmountCentimes);

            var cheque = await runtime.PromoterCheques.IssueAsync(
                approved.Id, "SYN-PROM-E2E-CHQ-1", new DateOnly(2026, 12, 10), Ct);
            await runtime.PromoterCheques.RecordLifecycleEventAsync(
                approved.Id, PromoterPaymentChequeEventType.Delivered, "SYN-DELIV-E2E", null, null, Ct);

            var clearDisb = await runtime.SdcLedger.RegisterPendingAsync(
                LedgerDirection.Disbursement, Money.FromDinars(4_250_000m), new DateOnly(2026, 12, 11), "SYN-SDC-CHQ-CLEAR", null, Ct);
            await runtime.SdcLedger.PostAsync(clearDisb.Id, "SYN-EV-CHQ-CLEAR", Ct);
            await runtime.PromoterCheques.RecordLifecycleEventAsync(
                approved.Id, PromoterPaymentChequeEventType.Cleared, "SYN-EV-CHQ-CLEAR", null, clearDisb.Id, Ct);

            // Remaining SDC balance = 4,000,000 + 2,000,000 - 4,250,000 = 1,750,000 DZD (OPN untouched at 150,000 DZD)
            Assert.Equal(Money.FromDinars(1_750_000m), await runtime.SdcLedger.GetPostedBalanceAsync(Ct));
            Assert.Equal(Money.FromDinars(150_000m), await runtime.OpnLedger.GetPostedBalanceAsync(Ct));

            // 6. FIN-17: Manual 1:1 Bank Reconciliation + cross-account guard + balance proof
            var stmt = await runtime.Reconciliation.CreateStatementAsync(
                TreasuryAccountCode.SDC, "SYN-STMT-SDC-DEC",
                new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 15),
                Money.Zero, Money.FromDinars(1_750_000m), Ct);
            var ln1 = await runtime.Reconciliation.AddStatementLineAsync(
                stmt.Id, LedgerDirection.Receipt, Money.FromDinars(4_000_000m), new DateOnly(2026, 12, 3), "SYN-LC-9901", null, Ct);
            var ln2 = await runtime.Reconciliation.AddStatementLineAsync(
                stmt.Id, LedgerDirection.Receipt, Money.FromDinars(2_000_000m), new DateOnly(2026, 12, 5), "SYN-DEP", null, Ct);
            var ln3 = await runtime.Reconciliation.AddStatementLineAsync(
                stmt.Id, LedgerDirection.Disbursement, Money.FromDinars(4_250_000m), new DateOnly(2026, 12, 11), "SYN-CHQ", null, Ct);

            // Cross-account match (OPN entry into SDC statement) must fail
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                runtime.Reconciliation.MatchStatementLineAsync(ln1.Id, opnRec.Id, Ct));

            await runtime.Reconciliation.MatchStatementLineAsync(ln1.Id, loanSdcReceipt.Id, Ct);
            await runtime.Reconciliation.MatchStatementLineAsync(ln2.Id, depSource.Id, Ct);
            await runtime.Reconciliation.MatchStatementLineAsync(ln3.Id, clearDisb.Id, Ct);

            // Double-matching same ledger entry to another line or mismatched statement fails
            var extraStmt = await runtime.Reconciliation.CreateStatementAsync(
                TreasuryAccountCode.SDC, "SYN-STMT-SDC-DUP",
                new DateOnly(2026, 12, 16), new DateOnly(2026, 12, 31), Money.Zero, Money.Zero, Ct);
            var extraLine = await runtime.Reconciliation.AddStatementLineAsync(
                extraStmt.Id, LedgerDirection.Receipt, Money.FromDinars(4_000_000m), new DateOnly(2026, 12, 18), "DUP", null, Ct);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                runtime.Reconciliation.MatchStatementLineAsync(extraLine.Id, loanSdcReceipt.Id, Ct));

            var proof = await runtime.Reconciliation.GetSummaryAsync(stmt.Id, Ct);
            Assert.Equal(3, proof.MatchedStatementLines.Count);
            Assert.Empty(proof.UnmatchedStatementLines);
            Assert.Empty(proof.UnmatchedPostedLedgerEntries);
            Assert.Equal(Money.Zero, proof.Difference);
            Assert.Contains(approved.Lines, l => l.AllocationEntryId == alloc1.Id);
            Assert.Equal(cheque.AmountCentimes, approved.TotalAmountCentimes);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MoneyBoundariesAndOverflow_AreStrictlyProtectedWithIntegerCentimes()
    {
        // Exact 1-centime precision without binary floating drift
        var pennyA = Money.FromCentimes(1);
        var pennyB = Money.FromCentimes(2);
        Assert.Equal(3L, (pennyA + pennyB).Centimes);
        Assert.Equal("0.03", (pennyA + pennyB).ToString());

        // Sub-centime fractional rejection (no silent floating rounding)
        Assert.Throws<ArgumentOutOfRangeException>(() => Money.FromDinars(0.001m));
        Assert.Equal(-500L, (Money.FromDinars(10m) - Money.FromDinars(15m)).Centimes);

        // Checked Int64 overflow guard
        var nearMax = Money.FromCentimes(long.MaxValue - 10);
        Assert.Throws<OverflowException>(() => _ = nearMax + Money.FromCentimes(11));
    }

    private static string NewRootDir(string suffix)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"SYN-FINR01-{suffix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
