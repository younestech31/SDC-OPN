using System.Text;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace NotaryPro.Domain.Tests.Documents;

/// <summary>
/// DOC-01 experimental technical spike for QuestPDF.
/// Generates strictly synthetic, non-official PDF samples to verify:
/// - Arabic letter shaping and RTL flow
/// - Mixed Arabic/French/DZD/ISO-date bidi rendering
/// - Offline embedded OFL-1.1 fonts (UseSystemFonts = false)
/// - A4 multi-page repeating table headers and row integrity (ShowEntire)
/// - A5 portrait layout, headers, footers, and page numbering
/// </summary>
public sealed class QuestPdfSpikeTests
{
    private const string ArabicFontFamily = "IBM Plex Sans Arabic";
    private const string MonoFontFamily = "IBM Plex Mono";
    private static readonly Lock FontRegistrationLock = new();
    private static bool _initialized;

    internal static void EnsureSpikeInitialized()
    {
        if (_initialized) return;
        lock (FontRegistrationLock)
        {
            if (_initialized) return;

            // Requires documented legal/licensing sign-off before production adoption (DOC-01 gate).
            QuestPDF.Settings.License = LicenseType.Community;
            // Prove zero reliance on host OS fonts for offline Windows/Linux portability.
            QuestPDF.Settings.UseSystemFonts = false;
            QuestPDF.Settings.EnableDetailedLayoutErrors = false;

            var fontDir = Path.Combine(AppContext.BaseDirectory, "Documents", "Fonts");
            RegisterRequiredFont(Path.Combine(fontDir, "IBMPlexSansArabic-Regular.ttf"));
            RegisterRequiredFont(Path.Combine(fontDir, "IBMPlexSansArabic-Bold.ttf"));
            RegisterRequiredFont(Path.Combine(fontDir, "IBMPlexMono-Regular.ttf"));

            _initialized = true;
        }
    }

    private static void RegisterRequiredFont(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Missing embedded spike font asset: {path}", path);

        using var stream = File.OpenRead(path);
        FontManager.RegisterFontFromStream(stream);
    }

    [Fact]
    public void Spike_A4_MultiPage_ArabicRtl_MixedFrench_And_EmbeddedFonts_GeneratesValidPdf()
    {
        EnsureSpikeInitialized();

        var pdfBytes = BuildSyntheticA4MultiPagePromoterPdf();

        Assert.True(pdfBytes.Length > 10_000, "Generated A4 spike PDF should contain embedded font subsets and content.");
        var latin1 = Encoding.Latin1.GetString(pdfBytes);
        Assert.StartsWith("%PDF-", latin1, StringComparison.Ordinal);
        Assert.Contains("/FontDescriptor", latin1, StringComparison.Ordinal);
        Assert.Contains("IBMPlexSansArabic", latin1, StringComparison.Ordinal);
        Assert.Contains("IBMPlexMono", latin1, StringComparison.Ordinal);

        // Verify multiple pages were generated (A4 page size ~ 595 x 842 pt)
        Assert.DoesNotContain("/Count 1\n", latin1, StringComparison.Ordinal);
        Assert.Contains("[0 0 595", latin1, StringComparison.Ordinal);

        MaybeExportSpikeArtifact("doc01-spike-a4-multipage.pdf", pdfBytes);
    }

    [Fact]
    public void Spike_A5_Portrait_ArabicRtl_DepositNotice_GeneratesValidPdf()
    {
        EnsureSpikeInitialized();

        var pdfBytes = BuildSyntheticA5DepositNoticePdf();

        Assert.True(pdfBytes.Length > 5_000, "Generated A5 spike PDF should contain embedded font subsets and content.");
        var latin1 = Encoding.Latin1.GetString(pdfBytes);
        Assert.StartsWith("%PDF-", latin1, StringComparison.Ordinal);
        Assert.Contains("/FontDescriptor", latin1, StringComparison.Ordinal);
        Assert.Contains("IBMPlexSansArabic", latin1, StringComparison.Ordinal);
        // A5 portrait MediaBox (~ 420 x 595 pt)
        Assert.Contains("[0 0 420", latin1, StringComparison.Ordinal);

        MaybeExportSpikeArtifact("doc01-spike-a5-notice.pdf", pdfBytes);
    }

    private static void MaybeExportSpikeArtifact(string fileName, byte[] pdfBytes)
    {
        var outDir = Environment.GetEnvironmentVariable("COMPTA_SPIKE_OUT");
        if (string.IsNullOrWhiteSpace(outDir)) return;
        Directory.CreateDirectory(outDir);
        File.WriteAllBytes(Path.Combine(outDir, fileName), pdfBytes);
    }

    internal static byte[] BuildSyntheticA4MultiPagePromoterPdf()
    {
        EnsureSpikeInitialized();

        var rows = Enumerable.Range(1, 36).Select(i => new
        {
            Index = i,
            FileRef = $"SYN-2026-{i:D3}",
            Client = i % 2 == 0
                ? $"بن علي محمد أمين — Lot A-{i:D2}"
                : $"خالد سليمان — Résidence Jasmin B-{i:D2}",
            Funding = i % 3 == 0
                ? "قرض بنكي BNA · Chèque N° 884120"
                : i % 3 == 1
                    ? "تسبيق مباشر SDC · Virement CPA"
                    : "صافي وديعة ضريبية · Dépôt Net",
            Date = $"2026-12-{(i % 28) + 1:D2}",
            Amount = $"{(125_000 + i * 7_500):N2} دج"
        }).ToList();

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(1.4f, Unit.Centimetre);
                page.PageColor(Colors.White);
                page.ContentFromRightToLeft();
                page.DefaultTextStyle(x => x.FontFamily(ArabicFontFamily).FontSize(9.5f).FontColor("#1F2937"));

                page.Header().Column(header =>
                {
                    header.Item().Background("#FEF3C7").Border(1).BorderColor("#F59E0B").Padding(6)
                        .Text("نموذج تجريبي اصطناعي (DOC-01 Spike) — مسودة تقنية غير صادرة رسمياً")
                        .Bold().FontSize(9).FontColor("#92400E").AlignCenter();

                    header.Item().PaddingTop(8).Row(row =>
                    {
                        row.RelativeItem(3).Column(col =>
                        {
                            col.Item().Text("مكتب التوثيق النموذجي — وهران (بيانات اصطناعية)").Bold().FontSize(13).FontColor("#203A5C");
                            col.Item().Text("تقرير اختبار الدفعة المجمعة للمرقّي العقاري · État de Paiement Promoteur").FontSize(10).FontColor("#4B5563");
                        });

                        row.RelativeItem(2).Border(1).BorderColor("#CBD5E1").Padding(6).Column(meta =>
                        {
                            meta.Item().Text(t =>
                            {
                                t.Span("مرجع الدفعة: ").Bold();
                                t.Span("\u2066SYN-BATCH-2026-0042\u2069").FontFamily(MonoFontFamily);
                            });
                            meta.Item().Text(t =>
                            {
                                t.Span("التاريخ: ").Bold();
                                t.Span("\u20662026-12-06\u2069").FontFamily(MonoFontFamily);
                            });
                        });
                    });

                    header.Item().PaddingTop(6).LineHorizontal(1.2f).LineColor("#203A5C");
                });

                page.Content().PaddingVertical(10).Column(content =>
                {
                    content.Spacing(8);

                    content.Item().Border(1).BorderColor("#E2E8F0").Background("#F8FAFC").Padding(8).Column(info =>
                    {
                        info.Spacing(4);
                        info.Item().Text(t =>
                        {
                            t.Span("المرقّي المستفيد: ").Bold();
                            t.Span("شركة العمران للترقية العقارية (SARL El-Omrane Promotion) — NIF: 001931019002418");
                        });
                        info.Item().Text(t =>
                        {
                            t.Span("اختبار التشكيل والنصوص المختلطة: ").Bold();
                            t.Span("بِسْمِ اللَّهِ — أَثْبَتَ الْمُوَثِّقُ التَّحْصِيلَ الْبَنْكِيَّ لِلْحِصَّةِ (\u2066A-04\u2069) بِمَبْلَغِ \u20661,250,450.75 DZD\u2069 لدى بنك \u2066BNA / CPA\u2069 بتاريخ \u20662026-12-06\u2069.");
                        });
                    });

                    content.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(28);
                            cols.ConstantColumn(86);
                            cols.RelativeColumn(2.2f);
                            cols.RelativeColumn(2.1f);
                            cols.ConstantColumn(70);
                            cols.ConstantColumn(92);
                        });

                        table.Header(h =>
                        {
                            static IContainer HeaderCell(IContainer c) =>
                                c.Background("#203A5C").Padding(5).AlignMiddle();

                            h.Cell().Element(HeaderCell).Text("#").Bold().FontColor(Colors.White).AlignCenter();
                            h.Cell().Element(HeaderCell).Text("مرجع الملف").Bold().FontColor(Colors.White);
                            h.Cell().Element(HeaderCell).Text("الزبون / الوحدة").Bold().FontColor(Colors.White);
                            h.Cell().Element(HeaderCell).Text("مصدر التمويل").Bold().FontColor(Colors.White);
                            h.Cell().Element(HeaderCell).Text("التاريخ").Bold().FontColor(Colors.White).AlignCenter();
                            h.Cell().Element(HeaderCell).Text("المبلغ (دج)").Bold().FontColor(Colors.White).AlignLeft();
                        });

                        foreach (var r in rows)
                        {
                            Color bg = r.Index % 2 == 0 ? Color.FromHex("#F8FAFC") : Colors.White;
                            IContainer BodyCell(IContainer c) =>
                                c.BorderBottom(0.5f).BorderColor("#E2E8F0").Background(bg).Padding(4.5f).AlignMiddle();

                            table.Cell().Element(BodyCell).ShowEntire().Text(r.Index.ToString()).AlignCenter();
                            table.Cell().Element(BodyCell).ShowEntire().Text(r.FileRef).FontFamily(MonoFontFamily).FontSize(8.5f).DirectionFromLeftToRight();
                            table.Cell().Element(BodyCell).ShowEntire().Text(r.Client);
                            table.Cell().Element(BodyCell).ShowEntire().Text(r.Funding);
                            table.Cell().Element(BodyCell).ShowEntire().Text(r.Date).FontFamily(MonoFontFamily).FontSize(8.5f).DirectionFromLeftToRight().AlignCenter();
                            table.Cell().Element(BodyCell).ShowEntire().Text(r.Amount).Bold().AlignLeft();
                        }
                    });

                    content.Item().ShowEntire().Border(1).BorderColor("#203A5C").Background("#F1F5F9").Padding(8).Column(summary =>
                    {
                        summary.Spacing(4);
                        summary.Item().Text("خلاصة الحسابات الاصطناعية (حساب الزبائن SDC المستقل عن OPN)").Bold().FontSize(10.5f).FontColor("#203A5C");
                        summary.Item().Text("مجموع العناصر المدرجة: 9,450,000.00 دج (تسعة ملايين وأربعمائة وخمسون ألف دينار جزائري) — شيك رقم CHQ-SYN-2026-01.");
                        summary.Item().Text(
                            "ملاحظة اختبار التفاف النص الطويل: يُحرَّر هذا النموذج التجريبي وفق مواصفة DOC-01 للتحقق من عدم قصّ الفقرات الطويلة عند امتداد الجدول على أكثر من صفحة، وضمان بقاء ترويسة الجدول متكررة في أعلى كل صفحة جديدة مع الحفاظ على اتجاه النص العربي من اليمين إلى اليسار وعزل الأرقام والمراجع الأجنبية مثل Réf. Notariale N° 2026/04-BNA دون انقلاب الحروف.")
                            .FontSize(8.5f).FontColor("#374151").LineHeight(1.35f);
                    });
                });

                page.Footer().Column(footer =>
                {
                    footer.Item().LineHorizontal(0.75f).LineColor("#CBD5E1");
                    footer.Item().PaddingTop(4).Row(row =>
                    {
                        row.RelativeItem().Text("نموذج اختبار DOC-01 — غير مخصص للإصدار الرسمي").FontSize(8).FontColor("#64748B");
                        row.RelativeItem().AlignLeft().Text(t =>
                        {
                            t.DefaultTextStyle(s => s.FontSize(8).FontColor("#475569"));
                            t.Span("صفحة ");
                            t.CurrentPageNumber();
                            t.Span(" من ");
                            t.TotalPages();
                        });
                    });
                });
            });
        }).GeneratePdf();
    }

    internal static byte[] BuildSyntheticA5DepositNoticePdf()
    {
        EnsureSpikeInitialized();

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A5);
                page.Margin(1.1f, Unit.Centimetre);
                page.PageColor(Colors.White);
                page.ContentFromRightToLeft();
                page.DefaultTextStyle(x => x.FontFamily(ArabicFontFamily).FontSize(9.5f).FontColor("#1F2937"));

                page.Header().Column(header =>
                {
                    header.Item().Background("#FEF3C7").Border(1).BorderColor("#F59E0B").Padding(4)
                        .Text("مسودة تجريبية A5 — غير صادرة رسمياً").Bold().FontSize(8.5f).FontColor("#92400E").AlignCenter();
                    header.Item().PaddingTop(6).Text("إشعار وديعة جبائية (نموذج اختباري A5)").Bold().FontSize(12).FontColor("#203A5C");
                    header.Item().Text("Avis de Dépôt Fiscal — Données Synthétiques").FontSize(8.5f).FontColor("#64748B");
                    header.Item().PaddingTop(4).LineHorizontal(1).LineColor("#B68A4B");
                });

                page.Content().PaddingVertical(10).Column(body =>
                {
                    body.Spacing(6);

                    void RowLine(string label, string value, bool mono = false)
                    {
                        body.Item().BorderBottom(0.5f).BorderColor("#E2E8F0").PaddingBottom(4).Row(r =>
                        {
                            r.RelativeItem(2).Text(label).Bold();
                            var val = r.RelativeItem(3).AlignLeft().Text(value);
                            if (mono) val.FontFamily(MonoFontFamily).DirectionFromLeftToRight();
                        });
                    }

                    RowLine("مرجع الوديعة:", "DEP-SYN-2026-009", mono: true);
                    RowLine("رقم الملف:", "NOT-2026-002", mono: true);
                    RowLine("المودِع:", "سليمان خالد (Vendeur)");
                    RowLine("أصل الوديعة (SDC):", "250,000.00 دج");
                    RowLine("الدين الجبائي الموثّق:", "50,000.00 دج");
                    RowLine("الصافي المستحق للمرقّي:", "200,000.00 دج");

                    body.Item().PaddingTop(6).Border(1).BorderColor("#CBD5E1").Background("#F8FAFC").Padding(6)
                        .Text("المعادلة المحاسبية: أصل الوديعة (250,000.00) = الدين الجبائي (50,000.00) + الصافي (200,000.00).")
                        .Bold().FontSize(8.5f).FontColor("#203A5C");
                });

                page.Footer().AlignLeft().Text(t =>
                {
                    t.DefaultTextStyle(s => s.FontSize(8).FontColor("#64748B"));
                    t.Span("صفحة ");
                    t.CurrentPageNumber();
                    t.Span(" من ");
                    t.TotalPages();
                });
            });
        }).GeneratePdf();
    }
}
