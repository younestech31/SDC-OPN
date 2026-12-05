using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Workspace;

public sealed record TreasuryReconciliationSummary(
    TreasuryStatement Statement,
    Money CalculatedStatementClosingBalance,
    Money CalculatedLedgerClosingBalance,
    Money Difference,
    Money StatementArithmeticDifference,
    IReadOnlyList<TreasuryStatementLine> MatchedStatementLines,
    IReadOnlyList<TreasuryStatementLine> UnmatchedStatementLines,
    IReadOnlyList<LedgerEntry> UnmatchedPostedLedgerEntries,
    IReadOnlyList<LedgerEntry> PendingLedgerEntries);
