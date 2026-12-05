namespace NotaryPro.Domain.Treasury;

/// <summary>
/// One of the two fixed treasury accounts managed by the office.
/// Account creation is controlled by the database migration, not user input.
/// </summary>
public sealed class TreasuryAccount
{
    private TreasuryAccount(Guid id, TreasuryAccountCode code, string displayName, bool isActive)
    {
        Id = id;
        Code = code;
        DisplayName = displayName;
        IsActive = isActive;
    }

    public Guid Id { get; }
    public TreasuryAccountCode Code { get; }
    public string DisplayName { get; }
    public bool IsActive { get; }

    public static TreasuryAccount Rehydrate(
        Guid id,
        TreasuryAccountCode code,
        string displayName,
        bool isActive)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("A valid treasury account identifier is required.", nameof(id));
        if (!Enum.IsDefined(code))
            throw new ArgumentOutOfRangeException(nameof(code));

        var normalizedName = displayName?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedName) || normalizedName.Length > 100)
            throw new ArgumentException("A valid account display name is required.", nameof(displayName));
        if (normalizedName.Any(char.IsControl))
            throw new ArgumentException("Control characters are not allowed.", nameof(displayName));

        return new TreasuryAccount(id, code, normalizedName, isActive);
    }
}
