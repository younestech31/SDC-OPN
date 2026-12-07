using NotaryPro.Web.Documents;

namespace NotaryPro.Domain.Tests.Documents;

public sealed class DocumentBidiTests
{
    [Theory]
    [InlineData("المبلغ 1 200 000,00 دج", "المبلغ \u20661 200 000,00\u2069 دج")]
    [InlineData("التاريخ 2026-12-07", "التاريخ \u20662026-12-07\u2069")]
    [InlineData("شيك CHQ-2026-001", "شيك \u2066CHQ-2026-001\u2069")]
    [InlineData("البنك BNA / CPA", "البنك \u2066BNA / CPA\u2069")]
    [InlineData("الموثق François Dupont", "الموثق \u2066François Dupont\u2069")]
    [InlineData("مبلغ 1\u202f200\u202f000,00 دج", "مبلغ \u20661\u202f200\u202f000,00\u2069 دج")]
    public void IsolatesMixedRuns(string input, string expected)
        => Assert.Equal(expected, QuestPdfDocumentRenderer.IsolateBidi(input));

    [Theory]
    [InlineData("1 200 000,00", true)]
    [InlineData("2026-12-07", true)]
    [InlineData("CHQ-2026-001", true)]
    [InlineData("BNA / CPA", true)]
    [InlineData("François Dupont", true)]
    [InlineData("1 200 000,00 دج", false)]
    [InlineData("محمد Dupont", false)]
    [InlineData("\u2066ABC\u2069", false)]
    [InlineData("—", false)]
    public void StandaloneLtrOnlyForUnmixedValues(string value, bool expected)
        => Assert.Equal(expected, QuestPdfDocumentRenderer.IsStandaloneLtr(value));

    [Fact]
    public void PreservesNestedExistingIsolatesAndProcessesOtherRuns()
    {
        const string input = "رقم \u2067عربي \u2066ABC\u2069\u2069 تاريخ 2026-12-07 مبلغ 1 200 000,00 دج";
        const string expected = "رقم \u2067عربي \u2066ABC\u2069\u2069 تاريخ \u20662026-12-07\u2069 مبلغ \u20661 200 000,00\u2069 دج";
        Assert.Equal(expected, QuestPdfDocumentRenderer.IsolateBidi(input));
        Assert.Equal(expected, QuestPdfDocumentRenderer.IsolateBidi(expected));
    }

    [Fact]
    public void HandlesUnbalancedMarkersWithoutDroppingText()
    {
        Assert.Equal("\u2069 \u2066ABC\u2069", QuestPdfDocumentRenderer.IsolateBidi("\u2069 ABC"));
        Assert.Equal("\u2066ABC\u2069 \u2068unfinished 123", QuestPdfDocumentRenderer.IsolateBidi("ABC \u2068unfinished 123"));
    }
}
