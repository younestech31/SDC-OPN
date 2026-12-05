namespace NotaryPro.Domain.Parties;

/// <summary>
/// Minimal reusable party identity for financial subledgers. Sensitive identity
/// numbers and contact details are intentionally outside this prototype.
/// </summary>
public sealed class Party
{
    private Party(Guid id, string displayName, PartyType partyType, string? notes, DateTimeOffset createdAtUtc)
    {
        Id = id;
        DisplayName = displayName;
        PartyType = partyType;
        Notes = notes;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; }
    public string DisplayName { get; }
    public PartyType PartyType { get; }
    public string? Notes { get; }
    public DateTimeOffset CreatedAtUtc { get; }

    public static Party Create(
        string displayName,
        PartyType partyType,
        string? notes,
        DateTimeOffset createdAtUtc)
    {
        var name = displayName?.Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("A party display name is required.", nameof(displayName));
        if (name.Length > 180)
            throw new ArgumentOutOfRangeException(nameof(displayName), "Maximum party name length is 180 characters.");
        if (name.Any(char.IsControl))
            throw new ArgumentException("Control characters are not allowed.", nameof(displayName));
        if (!Enum.IsDefined(partyType))
            throw new ArgumentOutOfRangeException(nameof(partyType));
        if (createdAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("A valid creation timestamp is required.", nameof(createdAtUtc));

        var normalizedNotes = notes?.Trim();
        if (string.IsNullOrEmpty(normalizedNotes))
            normalizedNotes = null;
        if (normalizedNotes?.Length > 300 || normalizedNotes?.Any(char.IsControl) == true)
            throw new ArgumentException("Party notes must be at most 300 characters and contain no control characters.", nameof(notes));

        return new Party(Guid.NewGuid(), name, partyType, normalizedNotes, createdAtUtc.ToUniversalTime());
    }

    public static Party Rehydrate(
        Guid id,
        string displayName,
        PartyType partyType,
        string? notes,
        DateTimeOffset createdAtUtc)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("A valid party identifier is required.", nameof(id));
        var validated = Create(displayName, partyType, notes, createdAtUtc);
        return new Party(id, validated.DisplayName, validated.PartyType, validated.Notes, validated.CreatedAtUtc);
    }
}
