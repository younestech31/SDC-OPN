using System.Data;
using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace.Models;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>
/// Shared ledger persistence with a fixed account scope. Account-specific
/// repositories expose only one of OPN or SDC to application services.
/// </summary>
public class SqliteTreasuryLedgerRepository : ITreasuryLedgerRepository
{
    private readonly SqliteOfficeDatabase _database;
    private readonly TreasuryAccountCode _accountCode;

    public SqliteTreasuryLedgerRepository(
        SqliteOfficeDatabase database,
        TreasuryAccountCode accountCode)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        if (!Enum.IsDefined(accountCode))
            throw new ArgumentOutOfRangeException(nameof(accountCode));
        _accountCode = accountCode;
    }

    public Task<Guid> GetAccountIdAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(
            (context, token) => GetAccountIdAsync(context, token),
            cancellationToken);

    public Task AddAsync(LedgerEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return _database.WithContextAsync(async (context, token) =>
        {
            // The repository is the shared write boundary for WPF and Web. Hold a
            // serializable SQLite write transaction across the duplicate check and
            // INSERT so another process/runtime cannot pass the same preflight.
            await using var transaction = await context.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, token);

            var accountId = await GetAccountIdAsync(context, token);
            if (entry.TreasuryAccountId != accountId)
                throw new InvalidOperationException($"The {_accountCode} ledger cannot accept an entry belonging to another treasury account.");
            if (entry.Status != LedgerEntryStatus.PendingEvidence)
                throw new InvalidOperationException("A new ledger entry must await evidence before posting.");

            var normalizedReference = NormalizeReference(entry.Reference);
            var candidates = await context.LedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId
                    && item.Direction == entry.Direction
                    && item.AmountCentimes == entry.Amount.Centimes
                    && item.OccurredOn == entry.OccurredOn)
                .Select(item => new { item.Id, item.Reference })
                .ToListAsync(token);
            var duplicate = candidates.FirstOrDefault(item =>
                string.Equals(
                    NormalizeReference(item.Reference),
                    normalizedReference,
                    StringComparison.OrdinalIgnoreCase));

            if (duplicate is not null)
            {
                var accountLabel = _accountCode == TreasuryAccountCode.OPN ? "OPN" : "SDC";
                var directionLabel = entry.Direction == LedgerDirection.Receipt ? "قبض" : "دفع";
                throw new InvalidOperationException(
                    $"توجد حركة {directionLabel} مطابقة مسبقاً في حساب {accountLabel} بنفس المبلغ والتاريخ والمرجع " +
                    $"(قيد {duplicate.Id:D})؛ رُفض تسجيل العملية المكررة.");
            }

            context.LedgerEntries.Add(ToRecord(entry));
            await context.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        }, cancellationToken);
    }

    public Task UpdateAsync(LedgerEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return _database.WithContextAsync(async (context, token) =>
        {
            // Re-check the disbursement against the current posted balance in the
            // same serializable transaction that changes PendingEvidence to Posted.
            // This is authoritative for every caller, not only the Web API.
            await using var transaction = await context.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, token);

            var accountId = await GetAccountIdAsync(context, token);
            if (entry.TreasuryAccountId != accountId)
                throw new InvalidOperationException($"The {_accountCode} ledger cannot update an entry belonging to another treasury account.");
            if (entry.Status != LedgerEntryStatus.Posted)
                throw new InvalidOperationException("Only a posted ledger entry can be saved by this operation.");

            var record = await context.LedgerEntries.SingleOrDefaultAsync(
                item => item.Id == entry.Id && item.TreasuryAccountId == accountId, token);

            if (record is null)
                throw new KeyNotFoundException($"Ledger entry '{entry.Id}' does not exist in {_accountCode}.");
            if (record.Status != LedgerEntryStatus.PendingEvidence)
                throw new InvalidOperationException("A ledger entry can only be posted once.");

            if (record.Direction == LedgerDirection.Disbursement)
            {
                var postedBalanceCentimes = await context.LedgerEntries.AsNoTracking()
                    .Where(item => item.TreasuryAccountId == accountId
                        && item.Status == LedgerEntryStatus.Posted)
                    .Select(item => item.Direction == LedgerDirection.Receipt
                        ? item.AmountCentimes
                        : -item.AmountCentimes)
                    .SumAsync(token);

                if (postedBalanceCentimes < record.AmountCentimes)
                {
                    var accountLabel = _accountCode == TreasuryAccountCode.OPN ? "OPN" : "SDC";
                    var balanceDinars = postedBalanceCentimes / 100m;
                    var amountDinars = record.AmountCentimes / 100m;
                    throw new InvalidOperationException(
                        $"رصيد حساب {accountLabel} المحصل ({balanceDinars:0.##} دج) لا يكفي لترحيل دفع بمبلغ {amountDinars:0.##} دج؛ " +
                        "ممنوع السالب — رُفض الترحيل.");
                }
            }

            record.Status = entry.Status;
            record.EvidenceReference = entry.EvidenceReference;
            record.PostedAtUtcUnixMs = entry.PostedAtUtc?.ToUnixTimeMilliseconds();
            await context.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        }, cancellationToken);
    }

    public Task<LedgerEntry?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var accountId = await GetAccountIdAsync(context, token);
            var record = await context.LedgerEntries.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == id && item.TreasuryAccountId == accountId, token);
            return record is null ? null : FromRecord(record);
        }, cancellationToken);

    public Task<IReadOnlyList<LedgerEntry>> ListRecentAsync(
        int take,
        CancellationToken cancellationToken = default)
    {
        if (take is < 1 or > 500)
            throw new ArgumentOutOfRangeException(nameof(take));

        return _database.WithContextAsync<IReadOnlyList<LedgerEntry>>(async (context, token) =>
        {
            var accountId = await GetAccountIdAsync(context, token);
            var records = await context.LedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId)
                .OrderByDescending(item => item.OccurredOn)
                .ThenByDescending(item => item.RecordedAtUtcUnixMs)
                .ThenByDescending(item => item.Id)
                .Take(take)
                .ToListAsync(token);

            return records.Select(FromRecord).ToArray();
        }, cancellationToken);
    }

    public Task<IReadOnlyList<LedgerEntry>> ListByDirectionAmountAndDateAsync(
        LedgerDirection direction,
        Money amount,
        DateOnly occurredOn,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<LedgerEntry>>(async (context, token) =>
        {
            var accountId = await GetAccountIdAsync(context, token);
            var records = await context.LedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId
                    && item.Direction == direction
                    && item.AmountCentimes == amount.Centimes
                    && item.OccurredOn == occurredOn)
                .OrderByDescending(item => item.OccurredOn)
                .ThenByDescending(item => item.RecordedAtUtcUnixMs)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    public Task<(int Pending, int Posted)> GetStatusCountsAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var accountId = await GetAccountIdAsync(context, token);
            var counts = await context.LedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId)
                .GroupBy(item => item.Status)
                .Select(group => new { Status = group.Key, Count = group.Count() })
                .ToListAsync(token);
            return (
                counts.FirstOrDefault(item => item.Status == LedgerEntryStatus.PendingEvidence)?.Count ?? 0,
                counts.FirstOrDefault(item => item.Status == LedgerEntryStatus.Posted)?.Count ?? 0);
        }, cancellationToken);

    public Task<TreasuryLedgerPage> QueryAsync(
        TreasuryLedgerQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.AccountCode != _accountCode)
            throw new InvalidOperationException($"The {_accountCode} ledger cannot answer a query for {query.AccountCode}.");

        var page = TreasuryLedgerQueryLimits.NormalizePage(query.Page);
        var pageSize = TreasuryLedgerQueryLimits.NormalizePageSize(query.PageSize);
        var reference = string.IsNullOrWhiteSpace(query.Reference) ? null : query.Reference.Trim();
        var isFiltered = reference is not null
            || query.Status is not null
            || query.Direction is not null
            || query.OccurredFrom is not null
            || query.OccurredTo is not null
            || query.ExactAmount is not null;

        return _database.WithContextAsync(async (context, token) =>
        {
            var accountId = await GetAccountIdAsync(context, token);
            var scoped = context.LedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId);

            if (query.Status is LedgerEntryStatus status)
                scoped = scoped.Where(item => item.Status == status);
            if (query.Direction is LedgerDirection direction)
                scoped = scoped.Where(item => item.Direction == direction);
            // occurred_on is persisted as zero-padded "yyyy-MM-dd" text (see
            // OfficeDbContext), so the converter makes this an ordinal range
            // compare that still uses the (account, occurred_on) index. Same
            // pattern as the promoter and reconciliation repositories.
            if (query.OccurredFrom is DateOnly occurredFrom)
                scoped = scoped.Where(item => item.OccurredOn >= occurredFrom);

            if (query.OccurredTo is DateOnly occurredTo)
                scoped = scoped.Where(item => item.OccurredOn <= occurredTo);
            if (query.ExactAmount is Money amount)
                scoped = scoped.Where(item => item.AmountCentimes == amount.Centimes);
            if (reference is not null)
            {
                var needle = reference.ToUpperInvariant();
                scoped = scoped.Where(item =>
                    (item.Reference != null && item.Reference.ToUpper().Contains(needle))
                    || (item.EvidenceReference != null && item.EvidenceReference.ToUpper().Contains(needle))
                    || (item.Notes != null && item.Notes.ToUpper().Contains(needle)));
            }

            var totalCount = await scoped.CountAsync(token);

            // (page - 1) * pageSize overflows int for a huge page number, and a
            // negative OFFSET is a broken query. A page past the end is defined
            // as empty, not an error.
            var skip = (long)(page - 1) * pageSize;
            var records = skip >= totalCount
                ? []
                : await scoped
                    .OrderByDescending(item => item.OccurredOn)
                    .ThenByDescending(item => item.RecordedAtUtcUnixMs)
                    .ThenByDescending(item => item.Id)
                    .Skip((int)skip)
                    .Take(pageSize)
                    .ToListAsync(token);

            var statusCounts = await context.LedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId)
                .GroupBy(item => item.Status)
                .Select(group => new { Status = group.Key, Count = group.Count() })
                .ToListAsync(token);
            var totalPending = statusCounts.FirstOrDefault(item => item.Status == LedgerEntryStatus.PendingEvidence)?.Count ?? 0;
            var totalPosted = statusCounts.FirstOrDefault(item => item.Status == LedgerEntryStatus.Posted)?.Count ?? 0;

            // Same projection shape as GetPostedBalanceAsync, which is already
            // exercised against SQLite in CI, so this stays a single SUM.
            var matchingPostedBalance = await scoped
                .Where(item => item.Status == LedgerEntryStatus.Posted)
                .Select(item => item.Direction == LedgerDirection.Receipt
                    ? item.AmountCentimes
                    : -item.AmountCentimes)
                .SumAsync(token);
            var accountPostedBalance = await context.LedgerEntries.AsNoTracking()
                .Where(item => item.TreasuryAccountId == accountId
                    && item.Status == LedgerEntryStatus.Posted)
                .Select(item => item.Direction == LedgerDirection.Receipt
                    ? item.AmountCentimes
                    : -item.AmountCentimes)
                .SumAsync(token);

            var entries = records.Select(FromRecord).ToArray();
            var runningBalances = isFiltered
                ? new Dictionary<Guid, (long Previous, long New)>()
                : await ComputePageRunningBalancesAsync(
                    context,
                    accountId,
                    entries,
                    accountPostedBalance,
                    skip,
                    token);

            return new TreasuryLedgerPage(
                _accountCode,
                page,
                pageSize,
                totalCount,
                totalPending,
                totalPosted,
                matchingPostedBalance,
                accountPostedBalance,
                entries
                    .Select(entry => new TreasuryLedgerPageEntry(
                        entry,
                        runningBalances.TryGetValue(entry.Id, out var running) ? running.Previous : null,
                        runningBalances.TryGetValue(entry.Id, out var runningNew) ? runningNew.New : null))
                    .ToArray());
        }, cancellationToken);
    }

    /// <summary>
    /// Running balances for an unfiltered page. The rows newer than this page
    /// are re-read (ids only) so the page's opening balance is exact rather than
    /// guessed; a filtered page has no continuous running-balance context and
    /// gets none.
    /// </summary>
    private static async Task<Dictionary<Guid, (long Previous, long New)>> ComputePageRunningBalancesAsync(
        OfficeDbContext context,
        Guid accountId,
        IReadOnlyList<LedgerEntry> pageEntries,
        long accountPostedBalance,
        long skip,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, (long Previous, long New)>(pageEntries.Count);
        if (pageEntries.Count == 0)
            return result;

        // Take the first `skip` rows (any status) in the exact paging order, then
        // keep only the posted ones. Filtering by status *before* Take would pick
        // the newest `skip` posted rows instead, which over-subtracts whenever the
        // skipped slice contains pending entries and pulls in rows from the page.
        var newerRows = await context.LedgerEntries.AsNoTracking()
            .Where(item => item.TreasuryAccountId == accountId)
            .OrderByDescending(item => item.OccurredOn)
            .ThenByDescending(item => item.RecordedAtUtcUnixMs)
            .ThenByDescending(item => item.Id)
            .Take((int)Math.Min(skip, int.MaxValue))
            .Select(item => new { item.Status, item.Direction, item.AmountCentimes })
            .ToListAsync(cancellationToken);

        // Start from the whole-account posted balance and undo everything newer
        // than this page; pending rows never move the balance.
        var running = accountPostedBalance;
        foreach (var newer in newerRows)
        {
            if (newer.Status != LedgerEntryStatus.Posted)
                continue;

            running = checked(running - (newer.Direction == LedgerDirection.Receipt
                ? newer.AmountCentimes
                : -newer.AmountCentimes));
        }

        foreach (var entry in pageEntries)
        {
            var next = running;
            if (entry.Status == LedgerEntryStatus.Posted)
            {
                running = checked(running - (entry.Direction == LedgerDirection.Receipt
                    ? entry.Amount.Centimes
                    : -entry.Amount.Centimes));
            }

            result[entry.Id] = (running, next);
        }

        return result;
    }

    public Task<Money> GetPostedBalanceAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var accountId = await GetAccountIdAsync(context, token);
            var signedCentimes = await context.LedgerEntries
                .Where(item => item.TreasuryAccountId == accountId
                    && item.Status == LedgerEntryStatus.Posted)
                .Select(item => item.Direction == LedgerDirection.Receipt
                    ? item.AmountCentimes
                    : -item.AmountCentimes)
                .SumAsync(token);

            return Money.FromCentimes(signedCentimes);
        }, cancellationToken);

    private async Task<Guid> GetAccountIdAsync(
        OfficeDbContext context,
        CancellationToken cancellationToken)
    {
        var accountId = await context.TreasuryAccounts.AsNoTracking()
            .Where(item => item.Code == _accountCode && item.IsActive)
            .Select(item => item.Id)
            .SingleOrDefaultAsync(cancellationToken);

        return accountId == Guid.Empty
            ? throw new InvalidOperationException($"The {_accountCode} treasury account is missing or inactive.")
            : accountId;
    }

    private static string? NormalizeReference(string? reference) =>
        string.IsNullOrWhiteSpace(reference) ? null : reference.Trim();

    private static LedgerEntryRecord ToRecord(LedgerEntry entry) => new()
    {
        Id = entry.Id,
        TreasuryAccountId = entry.TreasuryAccountId,
        Direction = entry.Direction,
        AmountCentimes = entry.Amount.Centimes,
        OccurredOn = entry.OccurredOn,
        RecordedAtUtcUnixMs = entry.RecordedAtUtc.ToUnixTimeMilliseconds(),
        Status = entry.Status,
        Reference = entry.Reference,
        EvidenceReference = entry.EvidenceReference,
        Notes = entry.Notes,
        PostedAtUtcUnixMs = entry.PostedAtUtc?.ToUnixTimeMilliseconds(),
        PaymentMethod = entry.PaymentMethod
    };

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
                : null,
            record.PaymentMethod);
}
