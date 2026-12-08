namespace NotaryPro.Application.Workspace.Models;

/// <summary>Bounds shared by the API surface and the ledger query service.</summary>
public static class TreasuryLedgerQueryLimits
{
    public const int MaxPageSize = 200;
    public const int DefaultPageSize = 50;

    public static int NormalizePage(int page) => page < 1 ? 1 : page;

    public static int NormalizePageSize(int pageSize) =>
        pageSize switch
        {
            < 1 => DefaultPageSize,
            > MaxPageSize => MaxPageSize,
            _ => pageSize
        };
}
