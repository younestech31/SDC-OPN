using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Workspace.Models;

/// <summary>
/// Server-side treasury ledger query (FIN-R05). The workspace snapshot only
/// carries a bounded display window, so search and paging over the full
/// account history must be a server query, not a client filter.
/// </summary>
public sealed record TreasuryLedgerQuery(
    TreasuryAccountCode AccountCode,
    string? Reference = null,
    LedgerEntryStatus? Status = null,
    LedgerDirection? Direction = null,
    DateOnly? OccurredFrom = null,
    DateOnly? OccurredTo = null,
    Money? ExactAmount = null,
    int Page = 1,
    int PageSize = 50);

/// <summary>
/// One page of the account history plus the total match count, so the UI can
/// state "showing 50 of 2 340" instead of pretending the window is everything.
/// </summary>
public sealed record TreasuryLedgerPage(
    TreasuryAccountCode AccountCode,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPendingCount,
    int TotalPostedCount,
    long MatchingPostedBalanceCentimes,
    long AccountPostedBalanceCentimes,
    IReadOnlyList<TreasuryLedgerPageEntry> Entries);

/// <summary>
/// A ledger entry inside a page. Running balances are null when the page was
/// reached through a filter, because a filtered page has no continuous
/// running-balance context and inventing one would be misleading.
/// </summary>
public sealed record TreasuryLedgerPageEntry(
    LedgerEntry Entry,
    long? PreviousBalanceCentimes,
    long? NewBalanceCentimes);
