using NotaryPro.Domain.Treasury;

namespace NotaryPro.Application.Abstractions;

public interface ITreasuryReconciliationRepository
{
    Task<Guid> GetAccountIdAsync(TreasuryAccountCode accountCode, CancellationToken cancellationToken = default);
    Task AddStatementAsync(TreasuryStatement statement, CancellationToken cancellationToken = default);
    Task<TreasuryStatement?> GetStatementAsync(Guid statementId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TreasuryStatement>> ListStatementsAsync(Guid accountId, CancellationToken cancellationToken = default);
    Task AddStatementLineAsync(TreasuryStatementLine line, CancellationToken cancellationToken = default);
    Task<TreasuryStatementLine?> GetStatementLineAsync(Guid lineId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TreasuryStatementLine>> ListStatementLinesAsync(Guid statementId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TreasuryStatementLine>> ListStatementLinesByAccountAsync(Guid accountId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LedgerEntry>> ListLedgerEntriesAsync(Guid accountId, DateOnly periodStart, DateOnly periodEnd, CancellationToken cancellationToken = default);
    Task MatchStatementLineAsync(Guid lineId, Guid ledgerEntryId, CancellationToken cancellationToken = default);
}
