using System.Text;
using NotaryPro.Web.Documents;

namespace NotaryPro.Domain.Tests.Documents;

/// <summary>Deterministic synthetic fixtures from the production renderer, not issued documents.</summary>
public sealed class DocumentVisualFixtureTests
{
    [Theory]
    [InlineData("A4", "Portrait")]
    [InlineData("A5", "Landscape")]
    public void ClientStatement_WithMixedTextAndMultipageRows_CanBeExported(string size, string orientation)
    {
        var rows = Enumerable.Range(1, 65).Select(i => (IReadOnlyDictionary<string, object?>)
            new Dictionary<string, object?>
            {
                ["index"] = i.ToString(), ["date"] = "2026-12-07", ["type"] = "تخصيص",
                ["amount"] = "1 200 000,00", ["reference"] = $"CHQ-2026-{i:D3}",
                ["file"] = "BNA / CPA"
            }).ToArray();
        var context = new Dictionary<string, object?>
        {
            ["office"] = new Dictionary<string, object?> { ["name"] = "مكتب اصطناعي", ["notary"] = "الموثق François Dupont", ["wilaya"] = "وهران" },
            ["party"] = new Dictionary<string, object?> { ["name"] = "أمينة بن علي / Amine Dupont", ["type"] = "فرد" },
            ["totals"] = new Dictionary<string, object?> { ["allocations"] = "1 200 000,00", ["payments"] = "0,00", ["balance"] = "1 200 000,00" },
            ["entries"] = rows,
            ["generatedOn"] = "2026-12-07"
        };
        var schema = RegulatedTemplateSchema.ParseAndValidate("client-statement",
            RegulatedTemplateSchema.GetDefaultComponentsJson("client-statement"));
        var pdf = QuestPdfDocumentRenderer.RenderPdf(schema,
            new DocumentBuildPayload("client-statement", context),
            new QuestPdfDocumentRenderer.RenderMetadata(false, null, 1,
                new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero), size, orientation));

        Assert.StartsWith("%PDF-", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
        var output = Environment.GetEnvironmentVariable("SDC_OPN_RTL_FIXTURES");
        if (!string.IsNullOrWhiteSpace(output))
        {
            Directory.CreateDirectory(output);
            File.WriteAllBytes(Path.Combine(output, $"synthetic-client-{size}-{orientation}.pdf"), pdf);
        }
    }
}
