using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Workspace;

public sealed class TreasuryReconciliationService(
    ITreasuryReconciliationRepository repository,
    IClock clock) : ITreasuryReconciliationService
{
    private readonly ITreasuryReconciliationRepository _repository =
        repository ?? throw new ArgumentNullException(nameof(repository));
    private readonly IClock _clock =
        clock ?? throw new ArgumentNullException(nameof(clock));

    public async Task<TreasuryStatement> CreateStatementAsync(
        TreasuryAccountCode accountCode,
        string reference,
        DateOnly periodStart,
        DateOnly periodEnd,
        Money openingBalance,
        Money closingBalance,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(accountCode))
            throw new ArgumentOutOfRangeException(nameof(accountCode));

        var accountId = await _repository.GetAccountIdAsync(accountCode, cancellationToken);
        var statement = TreasuryStatement.Create(
            accountId, reference, periodStart, periodEnd,
            openingBalance, closingBalance, _clock.UtcNow);
        await _repository.AddStatementAsync(statement, cancellationToken);
        return statement;
    }

    public async Task<IReadOnlyList<TreasuryStatement>> ListStatementsAsync(
        TreasuryAccountCode accountCode,
        CancellationToken cancellationToken = default)
    {
        var accountId = await _repository.GetAccountIdAsync(accountCode, cancellationToken);
        return await _repository.ListStatementsAsync(accountId, cancellationToken);
    }

    public async Task<TreasuryStatementLine> AddStatementLineAsync(
        Guid statementId,
        LedgerDirection direction,
        Money amount,
        DateOnly occurredOn,
        string? reference,
        string? description,
        CancellationToken cancellationToken = default)
    {
        var statement = await _repository.GetStatementAsync(statementId, cancellationToken)
            ?? throw new KeyNotFoundException($"Treasury statement '{statementId}' does not exist.");

        var line = TreasuryStatementLine.Create(
            statement, direction, amount, occurredOn, reference, description);
        await _repository.AddStatementLineAsync(line, cancellationToken);
        return line;
    }

    public Task MatchStatementLineAsync(
        Guid statementLineId,
        Guid ledgerEntryId,
        CancellationToken cancellationToken = default) =>
        _repository.MatchStatementLineAsync(statementLineId, ledgerEntryId, cancellationToken);

    public async Task<TreasuryReconciliationSummary> GetSummaryAsync(
        Guid statementId,
        CancellationToken cancellationToken = default)
    {
        var statement = await _repository.GetStatementAsync(statementId, cancellationToken)
            ?? throw new KeyNotFoundException($"Treasury statement '{statementId}' does not exist.");

        var lines = await _repository.ListStatementLinesAsync(statementId, cancellationToken);
        var ledgerEntries = await _repository.ListLedgerEntriesAsync(
            statement.TreasuryAccountId,
            statement.PeriodStart,
            statement.PeriodEnd,
            cancellationToken);

        var matchedLines = lines.Where(line => line.MatchedLedgerEntryId is not null).ToArray();
        var unmatchedLines = lines.Where(line => line.MatchedLedgerEntryId is null).ToArray();
        var matchedLedgerIds = matchedLines
            .Select(line => line.MatchedLedgerEntryId!.Value)
            .ToHashSet();

        var unmatchedPostedEntries = ledgerEntries
            .Where(entry => entry.Status == LedgerEntryStatus.Posted && !matchedLedgerIds.Contains(entry.Id))
            .ToArray();
        var pendingEntries = ledgerEntries
            .Where(entry => entry.Status == LedgerEntryStatus.PendingEvidence)
            .ToArray();

        var statementMovementTotal = lines.Aggregate(
            Money.Zero,
            (total, line) => total + SignedAmount(line.Direction, line.Amount));
        var ledgerMovementTotal = ledgerEntries
            .Where(entry => entry.Status == LedgerEntryStatus.Posted)
            .Aggregate(
                Money.Zero,
                (total, entry) => total + SignedAmount(entry.Direction, entry.Amount));

        var calculatedStatementClosing = statement.OpeningBalance + statementMovementTotal;
        var calculatedLedgerClosing = statement.OpeningBalance + ledgerMovementTotal;

        return new TreasuryReconciliationSummary(
            statement,
            calculatedStatementClosing,
            calculatedLedgerClosing,
            statement.ClosingBalance - calculatedLedgerClosing,
            statement.ClosingBalance - calculatedStatementClosing,
            matchedLines,
            unmatchedLines,
            unmatchedPostedEntries,
            pendingEntries);
    }

    private static Money SignedAmount(LedgerDirection direction, Money amount) =>
        direction == LedgerDirection.Receipt ? amount : Money.Zero - amount;
}
