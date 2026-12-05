using NotaryPro.Domain.Parties;

namespace NotaryPro.Domain.Tests.Domain;

public sealed class OfficePartyTests
{
    [Fact]
    public void Create_TrimsNameAndPreservesRole()
    {
        var party = OfficeParty.Create(
            Guid.NewGuid(),
            "  مشتري تجريبي  ",
            OfficePartyRole.Buyer,
            DateTimeOffset.Parse("2026-12-02T10:00:00Z"));

        Assert.Equal("مشتري تجريبي", party.FullName);
        Assert.Equal(OfficePartyRole.Buyer, party.Role);
        Assert.Equal(DateTimeOffset.Parse("2026-12-02T10:00:00Z"), party.CreatedAtUtc);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_RejectsBlankNames(string fullName)
    {
        Assert.Throws<ArgumentException>(() =>
            OfficeParty.Create(Guid.NewGuid(), fullName, OfficePartyRole.Other, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Create_RequiresAFile()
    {
        Assert.Throws<ArgumentException>(() =>
            OfficeParty.Create(Guid.Empty, "طرف", OfficePartyRole.Other, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Create_RejectsUndefinedRoles()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            OfficeParty.Create(Guid.NewGuid(), "طرف", (OfficePartyRole)99, DateTimeOffset.UtcNow));
    }
}
