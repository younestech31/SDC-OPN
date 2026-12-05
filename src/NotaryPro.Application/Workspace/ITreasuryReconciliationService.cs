using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Workspace;

public interface ITreasuryReconciliationService
{
    Task<TreasuryStatement> CreateStatementAsync(
        TreasuryAccountCode accountCode,
        string reference,
        DateOnly periodStart,
        DateOnly periodEnd,
        Money openingBalance,
        Money closingBalance,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TreasuryStatement>> ListStatementsAsync(TreasuryAccountCode accountCode, CancellationToken cancellationToken = default);

    Task<TreasuryStatementLine> AddStatementLineAsync(
        Guid statementId,
        LedgerDirection direction,
        Money amount,
        DateOnly occurredOn,
        string? reference,
        string? description,
        CancellationToken cancellationToken = default);

    Task MatchStatementLineAsync(
        Guid statementLineId,
        Guid ledgerEntryId,
        CancellationToken cancellationToken = default);

    Task<TreasuryReconciliationSummary> GetSummaryAsync(
        Guid statementId,
        CancellationToken cancellationToken = default);
}
