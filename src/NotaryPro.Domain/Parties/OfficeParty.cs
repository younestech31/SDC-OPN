namespace NotaryPro.Domain.Parties;

/// <summary>
/// Minimal party data linked to one office file. Identity documents and
/// sensitive identifiers are deliberately excluded from this prototype.
/// </summary>
public sealed class OfficeParty
{
    private OfficeParty(Guid id, Guid officeFileId, string fullName, OfficePartyRole role, DateTimeOffset createdAtUtc)
    {
        Id = id;
        OfficeFileId = officeFileId;
        FullName = fullName;
        Role = role;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; }
    public Guid OfficeFileId { get; }
    public string FullName { get; }
    public OfficePartyRole Role { get; }
    public DateTimeOffset CreatedAtUtc { get; }

    public static OfficeParty Create(
        Guid officeFileId,
        string fullName,
        OfficePartyRole role,
        DateTimeOffset createdAtUtc)
    {
        if (officeFileId == Guid.Empty)
            throw new ArgumentException("An office file is required.", nameof(officeFileId));
        if (!Enum.IsDefined(role))
            throw new ArgumentOutOfRangeException(nameof(role));

        var name = fullName?.Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("A party name is required.", nameof(fullName));
        if (name.Length > 180)
            throw new ArgumentOutOfRangeException(nameof(fullName), "Maximum party name length is 180 characters.");
        if (name.Any(char.IsControl))
            throw new ArgumentException("Control characters are not allowed.", nameof(fullName));

        return new OfficeParty(Guid.NewGuid(), officeFileId, name, role, createdAtUtc.ToUniversalTime());
    }

    public static OfficeParty Rehydrate(
        Guid id,
        Guid officeFileId,
        string fullName,
        OfficePartyRole role,
        DateTimeOffset createdAtUtc)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("A valid party identifier is required.", nameof(id));

        var validated = Create(officeFileId, fullName, role, createdAtUtc);
        return new OfficeParty(
            id,
            validated.OfficeFileId,
            validated.FullName,
            validated.Role,
            validated.CreatedAtUtc);
    }
}
