using NotaryPro.Domain.Files;

namespace NotaryPro.Domain.Tests.Domain;

public sealed class OfficeFileTests
{
    [Fact]
    public void Create_TrimsReferenceAndTitle()
    {
        var file = OfficeFile.Create(
            "  TEST-001  ",
            "  ملف تجريبي  ",
            new DateOnly(2026, 12, 2),
            DateTimeOffset.Parse("2026-12-02T10:00:00Z"));

        Assert.Equal("TEST-001", file.Reference);
        Assert.Equal("ملف تجريبي", file.Title);
        Assert.Equal(OfficeFileStatus.Open, file.Status);
    }

    [Theory]
    [InlineData("", "عنوان")]
    [InlineData("   ", "عنوان")]
    [InlineData("مرجع", "")]
    [InlineData("مرجع", "   ")]
    public void Create_RejectsMissingRequiredText(string reference, string title)
    {
        Assert.Throws<ArgumentException>(() => OfficeFile.Create(
            reference,
            title,
            new DateOnly(2026, 12, 2),
            DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Archive_RequiresTheFileToBeClosedFirst()
    {
        var file = OfficeFile.Create(
            "TEST-002",
            "ملف تجريبي",
            new DateOnly(2026, 12, 2),
            DateTimeOffset.UtcNow);

        Assert.Throws<InvalidOperationException>(() => file.Archive());

        file.Close();
        file.Archive();

        Assert.Equal(OfficeFileStatus.Archived, file.Status);
    }
}
