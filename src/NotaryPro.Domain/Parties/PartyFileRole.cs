namespace NotaryPro.Domain.Parties;

/// <summary>
/// A role held by a reusable party in one office file. One party may have
/// several roles in the same file and may participate in many files.
/// </summary>
public sealed class PartyFileRole
{
    private PartyFileRole(
        Guid id,
        Guid partyId,
        Guid officeFileId,
        PartyFileRoleType role,
        DateTimeOffset createdAtUtc)
    {
        Id = id;
        PartyId = partyId;
        OfficeFileId = officeFileId;
        Role = role;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; }
    public Guid PartyId { get; }
    public Guid OfficeFileId { get; }
    public PartyFileRoleType Role { get; }
    public DateTimeOffset CreatedAtUtc { get; }

    public static PartyFileRole Create(
        Guid partyId,
        Guid officeFileId,
        PartyFileRoleType role,
        DateTimeOffset createdAtUtc)
    {
        if (partyId == Guid.Empty || officeFileId == Guid.Empty)
            throw new ArgumentException("A party and office file are required.");
        if (!Enum.IsDefined(role))
            throw new ArgumentOutOfRangeException(nameof(role));
        if (createdAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("A valid creation timestamp is required.", nameof(createdAtUtc));

        return new PartyFileRole(
            Guid.NewGuid(), partyId, officeFileId, role, createdAtUtc.ToUniversalTime());
    }

    public static PartyFileRole Rehydrate(
        Guid id,
        Guid partyId,
        Guid officeFileId,
        PartyFileRoleType role,
        DateTimeOffset createdAtUtc)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("A valid party-file role identifier is required.", nameof(id));
        var validated = Create(partyId, officeFileId, role, createdAtUtc);
        return new PartyFileRole(
            id, validated.PartyId, validated.OfficeFileId, validated.Role, validated.CreatedAtUtc);
    }
}
