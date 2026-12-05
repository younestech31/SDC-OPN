using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Infrastructure.Persistence;

public sealed class SqliteTreasuryReconciliationRepository(
    SqliteOfficeDatabase database) : ITreasuryReconciliationRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task<Guid> GetAccountIdAsync(
        TreasuryAccountCode accountCode,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(accountCode))
            throw new ArgumentOutOfRangeException(nameof(accountCode));

        return _database.WithContextAsync(async (context, token) =>
        {
            var accountId = await context.TreasuryAccounts.AsNoTracking()
                .Where(item => item.Code == accountCode && item.IsActive)
                .Select(item => item.Id)
                .SingleOrDefaultAsync(token);

            return accountId == Guid.Empty
                ? throw new InvalidOperationException($"The {accountCode} treasury account is missing or inactive.")
                : accountId;
        }, cancellationToken);
    }

    public Task AddStatementAsync(
        TreasuryStatement statement,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(statement);

        return _database.WithContextAsync(async (context, token) =>
        {
            var accountExists = await context.TreasuryAccounts.AsNoTracking()
                .AnyAsync(item => item.Id == statement.TreasuryAccountId && item.IsActive, token);
            if (!accountExists)
                throw new InvalidOperationException("The statement treasury account does not exist or is inactive.");

            context.TreasuryStatements.Add(ToRecord(statement));
            try
            {
                await context.SaveChangesAsync(token);
            }
            catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception))
            {
                throw new InvalidOperationException(
                    "A statement with this reference or period already exists for this treasury account.",
                    exception);
            }
        }, cancellationToken);
    }

    public Task<TreasuryStatement?> GetStatementAsync(
        Guid statementId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.TreasuryStatements.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == statementId, token);
            return record is null ? null : FromRecord(record);
        }, cancellationToken);

    public Task<IReadOnlyList<TreasuryStatement>> ListStatementsAsync(
        Guid accountId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<TreasuryStatement>>(async (context, token) =>
        {
            var records = await context.TreasuryStatements.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId)
                .OrderByDescending(item => item.PeriodEnd)
                .ThenBy(item => item.Reference)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    public Task AddStatementLineAsync(
        TreasuryStatementLine line,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(line);

        return _database.WithContextAsync(async (context, token) =>
        {
            var statement = await context.TreasuryStatements.AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.Id == line.StatementId
                        && item.TreasuryAccountId == line.TreasuryAccountId,
                    token);
            if (statement is null)
                throw new InvalidOperationException("The statement line does not belong to an existing statement and account.");
            if (line.OccurredOn < statement.PeriodStart || line.OccurredOn > statement.PeriodEnd)
                throw new InvalidOperationException("The statement line date falls outside the statement period.");

            context.TreasuryStatementLines.Add(ToRecord(line));
            await context.SaveChangesAsync(token);
        }, cancellationToken);
    }

    public Task<TreasuryStatementLine?> GetStatementLineAsync(
        Guid lineId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.TreasuryStatementLines.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == lineId, token);
            return record is null ? null : FromRecord(record);
        }, cancellationToken);

    public Task<IReadOnlyList<TreasuryStatementLine>> ListStatementLinesAsync(
        Guid statementId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<TreasuryStatementLine>>(async (context, token) =>
        {
            var records = await context.TreasuryStatementLines.AsNoTracking()
                .Where(item => item.StatementId == statementId)
                .OrderBy(item => item.OccurredOn)
                .ThenBy(item => item.Id)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    public Task<IReadOnlyList<TreasuryStatementLine>> ListStatementLinesByAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<TreasuryStatementLine>>(async (context, token) =>
        {
            var records = await context.TreasuryStatementLines.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId)
                .OrderBy(item => item.OccurredOn)
                .ThenBy(item => item.Id)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    public Task<IReadOnlyList<LedgerEntry>> ListLedgerEntriesAsync(
        Guid accountId,
        DateOnly periodStart,
        DateOnly periodEnd,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<LedgerEntry>>(async (context, token) =>
        {
            var records = await context.LedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId
                    && item.OccurredOn >= periodStart
                    && item.OccurredOn <= periodEnd)
                .OrderBy(item => item.OccurredOn)
                .ThenBy(item => item.RecordedAtUtcUnixMs)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    public Task MatchStatementLineAsync(
        Guid lineId,
        Guid ledgerEntryId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var lineRecord = await context.TreasuryStatementLines.SingleOrDefaultAsync(
                item => item.Id == lineId, token);
            if (lineRecord is null)
                throw new KeyNotFoundException($"Treasury statement line '{lineId}' does not exist.");

            var ledgerRecord = await context.LedgerEntries.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == ledgerEntryId, token);
            if (ledgerRecord is null)
                throw new KeyNotFoundException($"Ledger entry '{ledgerEntryId}' does not exist.");

            var statementRecord = await context.TreasuryStatements.AsNoTracking()
                .SingleAsync(item => item.Id == lineRecord.StatementId, token);
            var line = FromRecord(lineRecord);
            var ledgerEntry = FromRecord(ledgerRecord);
            if (ledgerEntry.OccurredOn < statementRecord.PeriodStart
                || ledgerEntry.OccurredOn > statementRecord.PeriodEnd)
                throw new InvalidOperationException("The ledger entry falls outside the statement period.");
            line.Match(ledgerEntry);

            lineRecord.MatchedLedgerEntryId = ledgerEntry.Id;
            try
            {
                await context.SaveChangesAsync(token);
            }
            catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception))
            {
                throw new InvalidOperationException(
                    "This ledger entry is already matched to another statement line.",
                    exception);
            }
        }, cancellationToken);

    private static bool IsUniqueConstraintViolation(DbUpdateException exception) =>
        exception.InnerException is Microsoft.Data.Sqlite.SqliteException sqlite
        && sqlite.SqliteErrorCode == 19;

    private static TreasuryStatementRecord ToRecord(TreasuryStatement statement) => new()
    {
        Id = statement.Id,
        TreasuryAccountId = statement.TreasuryAccountId,
        Reference = statement.Reference,
        PeriodStart = statement.PeriodStart,
        PeriodEnd = statement.PeriodEnd,
        OpeningBalanceCentimes = statement.OpeningBalance.Centimes,
        ClosingBalanceCentimes = statement.ClosingBalance.Centimes,
        RecordedAtUtcUnixMs = statement.RecordedAtUtc.ToUnixTimeMilliseconds()
    };

    private static TreasuryStatement FromRecord(TreasuryStatementRecord record) =>
        TreasuryStatement.Rehydrate(
            record.Id,
            record.TreasuryAccountId,
            record.Reference,
            record.PeriodStart,
            record.PeriodEnd,
            Money.FromCentimes(record.OpeningBalanceCentimes),
            Money.FromCentimes(record.ClosingBalanceCentimes),
            DateTimeOffset.FromUnixTimeMilliseconds(record.RecordedAtUtcUnixMs));

    private static TreasuryStatementLineRecord ToRecord(TreasuryStatementLine line) => new()
    {
        Id = line.Id,
        StatementId = line.StatementId,
        TreasuryAccountId = line.TreasuryAccountId,
        Direction = line.Direction,
        AmountCentimes = line.Amount.Centimes,
        OccurredOn = line.OccurredOn,
        Reference = line.Reference,
        Description = line.Description,
        MatchedLedgerEntryId = line.MatchedLedgerEntryId
    };

    private static TreasuryStatementLine FromRecord(TreasuryStatementLineRecord record) =>
        TreasuryStatementLine.Rehydrate(
            record.Id,
            record.StatementId,
            record.TreasuryAccountId,
            record.Direction,
            Money.FromCentimes(record.AmountCentimes),
            record.OccurredOn,
            record.Reference,
            record.Description,
            record.MatchedLedgerEntryId);

    private static LedgerEntry FromRecord(LedgerEntryRecord record) =>
        LedgerEntry.Rehydrate(
            record.Id,
            record.TreasuryAccountId,
            record.Direction,
            Money.FromCentimes(record.AmountCentimes),
            record.OccurredOn,
            DateTimeOffset.FromUnixTimeMilliseconds(record.RecordedAtUtcUnixMs),
            record.Reference,
            record.Notes,
            record.Status,
            record.EvidenceReference,
            record.PostedAtUtcUnixMs is long postedAt
                ? DateTimeOffset.FromUnixTimeMilliseconds(postedAt)
                : null);
}
