using System.Text;
using System.Text.RegularExpressions;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace NotaryPro.Web.Documents;

/// <summary>
/// Offline-first QuestPDF document renderer (DOC-02 / DOC-03 / DOC-04).
/// Uses bundled IBM Plex Sans Arabic and IBM Plex Mono (OFL-1.1) fonts with
/// UseSystemFonts = false so Windows/Linux builds render identically offline.
/// </summary>
public static partial class QuestPdfDocumentRenderer
{
    public sealed record RenderMetadata(
        bool IsOfficial,
        string? DocumentNumber,
        int TemplateVersionNumber,
        DateTimeOffset GeneratedAtUtc,
        string PaperSize = "A4",
        string Orientation = "Portrait",
        string? RevisesDocumentNumber = null,
        string? RevisionReason = null);

    private const string ArabicFontFamily = "IBM Plex Sans Arabic";
    private const string MonoFontFamily = "IBM Plex Mono";
    private static readonly Lock FontInitLock = new();
    private static bool _fontsInitialized;

    [GeneratedRegex(@"[A-Za-z0-9À-ÖØ-öø-ʯ](?:[A-Za-z0-9À-ÖØ-öø-ʯ.,:/_+\- \u00A0\u202F]*[A-Za-z0-9À-ÖØ-öø-ʯ])?", RegexOptions.CultureInvariant)]
    private static partial Regex EmbeddedLtrRunRegex();

    internal static void EnsureFontsInitialized()
    {
        if (_fontsInitialized)
            return;

        lock (FontInitLock)
        {
            if (_fontsInitialized)
                return;

            QuestPDF.Settings.License = LicenseType.Community;
            QuestPDF.Settings.UseSystemFonts = false;
            QuestPDF.Settings.EnableDetailedLayoutErrors = false;

            var candidateDirs = new[]
            {
                Path.Combine(AppContext.BaseDirectory, "Documents", "Fonts"),
                Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "src", "NotaryPro.Web", "Documents", "Fonts")),
                Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "src", "NotaryPro.Web", "Documents", "Fonts"))
            };

            var fontDir = candidateDirs.FirstOrDefault(dir =>
                File.Exists(Path.Combine(dir, "IBMPlexSansArabic-Regular.ttf"))
                && File.Exists(Path.Combine(dir, "IBMPlexSansArabic-Bold.ttf"))
                && File.Exists(Path.Combine(dir, "IBMPlexMono-Regular.ttf")));

            if (fontDir is null)
            {
                throw new FileNotFoundException(
                    "تعذّر العثور على حزمة الخطوط المضمّنة (IBM Plex Sans Arabic / IBM Plex Mono) للتوليد دون اتصال.");
            }

            RegisterFontFile(Path.Combine(fontDir, "IBMPlexSansArabic-Regular.ttf"));
            RegisterFontFile(Path.Combine(fontDir, "IBMPlexSansArabic-Bold.ttf"));
            RegisterFontFile(Path.Combine(fontDir, "IBMPlexMono-Regular.ttf"));

            _fontsInitialized = true;
        }
    }

    private static void RegisterFontFile(string path)
    {
        using var stream = File.OpenRead(path);
        FontManager.RegisterFontFromStream(stream);
    }

    public static byte[] RenderPdf(
        ParsedTemplateSchema schema,
        DocumentBuildPayload payload,
        RenderMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(metadata);

        EnsureFontsInitialized();

        var context = payload.Context;
        var pageSize = ResolvePageSize(metadata.PaperSize, metadata.Orientation);
        var isA5 = string.Equals(metadata.PaperSize, "A5", StringComparison.OrdinalIgnoreCase);

        var headerNode = schema.Components.FirstOrDefault(c => c.Kind == "Header");
        var footerNode = schema.Components.FirstOrDefault(c => c.Kind == "Footer");
        var bodyNodes = schema.Components
            .Where(c => c.Kind is not ("Header" or "Footer"))
            .ToArray();

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(pageSize);
                page.Margin(isA5 ? 1.1f : 1.4f, Unit.Centimetre);
                page.PageColor(Colors.White);
                page.ContentFromRightToLeft();
                page.DefaultTextStyle(style => style
                    .FontFamily(ArabicFontFamily)
                    .FontSize(isA5 ? 9.0f : 9.5f)
                    .FontColor("#1F2937"));

                if (!metadata.IsOfficial)
                {
                    page.Background().AlignMiddle().AlignCenter().Rotate(-32).Text("مسودة معاينة — غير رسمية")
                        .FontSize(isA5 ? 28 : 38)
                        .Bold()
                        .FontColor("#1492400E");
                }

                page.Header().Column(header =>
                {
                    RenderStatusBanner(header, metadata, isA5);
                    if (headerNode is not null)
                    {
                        RenderHeaderComponent(header, headerNode, context, metadata, isA5);
                    }
                    else
                    {
                        RenderDefaultHeader(header, schema.Spec.DisplayName, context, metadata, isA5);
                    }
                    header.Item().PaddingTop(5).LineHorizontal(1.2f).LineColor("#203A5C");
                });

                page.Content().PaddingVertical(8).Column(body =>
                {
                    body.Spacing(isA5 ? 6 : 8);

                    if (!string.IsNullOrWhiteSpace(metadata.RevisesDocumentNumber))
                    {
                        body.Item().ShowEntire().Border(1).BorderColor("#B45309").Background("#FFFBEB").Padding(6).Column(rev =>
                        {
                            rev.Spacing(2);
                            rev.Item().Text(IsolateBidi($"وثيقة تصحيحية — تعدّل الوثيقة السابقة: {metadata.RevisesDocumentNumber}"))
                                .Bold().FontSize(9).FontColor("#92400E");
                            if (!string.IsNullOrWhiteSpace(metadata.RevisionReason))
                            {
                                rev.Item().Text(IsolateBidi($"سبب التصحيح: {metadata.RevisionReason}"))
                                    .FontSize(8.5f).FontColor("#78350F");
                            }
                        });
                    }

                    foreach (var node in bodyNodes)
                    {
                        RenderBodyNode(body, node, context, isA5);
                    }
                });

                page.Footer().Column(footer =>
                {
                    footer.Item().LineHorizontal(0.75f).LineColor("#CBD5E1");
                    footer.Item().PaddingTop(4).Row(row =>
                    {
                        var footerText = footerNode is not null && !string.IsNullOrWhiteSpace(footerNode.Text)
                            ? RegulatedTemplateSchema.Interpolate(footerNode.Text, context)
                            : metadata.IsOfficial
                                ? $"وثيقة رسمية مؤرشفة رقم {metadata.DocumentNumber} — قالب v{metadata.TemplateVersionNumber}"
                                : "مسودة معاينة غير صادرة رسمياً";

                        row.RelativeItem(3).Text(IsolateBidi(footerText))
                            .FontSize(7.8f)
                            .FontColor("#64748B");

                        row.RelativeItem(1).AlignLeft().Text(t =>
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

    private static PageSize ResolvePageSize(string paperSize, string orientation)
    {
        var baseSize = string.Equals(paperSize, "A5", StringComparison.OrdinalIgnoreCase)
            ? PageSizes.A5
            : PageSizes.A4;

        return string.Equals(orientation, "Landscape", StringComparison.OrdinalIgnoreCase)
            ? baseSize.Landscape()
            : baseSize.Portrait();
    }

    private static void RenderStatusBanner(ColumnDescriptor header, RenderMetadata metadata, bool isA5)
    {
        if (!metadata.IsOfficial)
        {
            header.Item().Background("#FEF3C7").Border(1).BorderColor("#F59E0B").Padding(4)
                .Text("مسودة معاينة غير رسمية — لا تُعتمد كوثيقة صادرة")
                .Bold().FontSize(isA5 ? 8 : 8.5f).FontColor("#92400E").AlignCenter();
        }
        else if (!string.IsNullOrWhiteSpace(metadata.RevisesDocumentNumber))
        {
            header.Item().Background("#EFF6FF").Border(1).BorderColor("#2563EB").Padding(4)
                .Text(IsolateBidi($"وثيقة رسمية مصحّحة رقم {metadata.DocumentNumber} — تعدّل {metadata.RevisesDocumentNumber}"))
                .Bold().FontSize(isA5 ? 8 : 8.5f).FontColor("#1E3A8A").AlignCenter();
        }
    }

    private static void RenderHeaderComponent(
        ColumnDescriptor header,
        TemplateComponentNode node,
        IReadOnlyDictionary<string, object?> context,
        RenderMetadata metadata,
        bool isA5)
    {
        var title = RegulatedTemplateSchema.Interpolate(node.Title ?? string.Empty, context);
        var subtitle = string.IsNullOrWhiteSpace(node.Subtitle)
            ? null
            : RegulatedTemplateSchema.Interpolate(node.Subtitle, context);

        header.Item().PaddingTop(6).Row(row =>
        {
            row.RelativeItem(3).Column(col =>
            {
                col.Spacing(2);
                if (node.ShowOfficeMeta)
                {
                    var officeName = RegulatedTemplateSchema.ResolveScalar(context, "office.name");
                    var notaryName = RegulatedTemplateSchema.ResolveScalar(context, "office.notary");
                    var wilaya = RegulatedTemplateSchema.ResolveScalar(context, "office.wilaya");
                    var taxId = RegulatedTemplateSchema.ResolveScalar(context, "office.taxId");
                    col.Item().Text(IsolateBidi(officeName)).Bold().FontSize(isA5 ? 10 : 11).FontColor("#203A5C");
                    var metaParts = new List<string>();
                    if (notaryName != "—") metaParts.Add($"الموثّق: {notaryName}");
                    if (wilaya != "—") metaParts.Add($"الولاية: {wilaya}");
                    if (taxId != "—") metaParts.Add($"NIF: {taxId}");
                    if (metaParts.Count > 0)
                        col.Item().Text(IsolateBidi(string.Join(" · ", metaParts))).FontSize(8).FontColor("#4B5563");
                }

                col.Item().PaddingTop(2).Text(IsolateBidi(title)).Bold().FontSize(isA5 ? 12 : 14).FontColor("#111827");
                if (!string.IsNullOrWhiteSpace(subtitle))
                    col.Item().Text(IsolateBidi(subtitle)).FontSize(isA5 ? 8.5f : 9.5f).FontColor("#475569");
            });

            if (node.ShowIssueMeta)
            {
                row.RelativeItem(2).Border(1).BorderColor("#CBD5E1").Background("#F8FAFC").Padding(6).Column(meta =>
                {
                    meta.Spacing(2);
                    if (metadata.IsOfficial && !string.IsNullOrWhiteSpace(metadata.DocumentNumber))
                    {
                        meta.Item().Text(t =>
                        {
                            t.Span("رقم الوثيقة: ").Bold().FontSize(8);
                            t.Span($"\u2066{metadata.DocumentNumber}\u2069").FontFamily(MonoFontFamily).FontSize(8);
                        });
                    }
                    else
                    {
                        meta.Item().Text("الحالة: مسودة معاينة").Bold().FontSize(8).FontColor("#92400E");
                    }

                    meta.Item().Text(t =>
                    {
                        t.Span("إصدار القالب: ").Bold().FontSize(8);
                        t.Span($"\u2066v{metadata.TemplateVersionNumber}\u2069").FontFamily(MonoFontFamily).FontSize(8);
                    });

                    meta.Item().Text(t =>
                    {
                        t.Span("التاريخ: ").Bold().FontSize(8);
                        t.Span($"\u2066{metadata.GeneratedAtUtc.UtcDateTime:yyyy-MM-dd HH:mm} UTC\u2069")
                            .FontFamily(MonoFontFamily).FontSize(7.5f);
                    });
                });
            }
        });
    }

    private static void RenderDefaultHeader(
        ColumnDescriptor header,
        string displayName,
        IReadOnlyDictionary<string, object?> context,
        RenderMetadata metadata,
        bool isA5)
    {
        RenderHeaderComponent(
            header,
            new TemplateComponentNode
            {
                Kind = "Header",
                Title = displayName,
                Subtitle = "مكتب التوثيق — {{office.name}}",
                ShowOfficeMeta = true,
                ShowIssueMeta = true
            },
            context,
            metadata,
            isA5);
    }

    private static void RenderBodyNode(
        ColumnDescriptor body,
        TemplateComponentNode node,
        IReadOnlyDictionary<string, object?> context,
        bool isA5)
    {
        switch (node.Kind)
        {
            case "Heading":
            {
                var fontSize = node.Level switch
                {
                    1 => isA5 ? 12.5f : 14f,
                    2 => isA5 ? 11f : 12f,
                    _ => isA5 ? 9.8f : 10.5f
                };
                var text = RegulatedTemplateSchema.Interpolate(node.Text ?? string.Empty, context);
                body.Item().PaddingTop(3).Text(IsolateBidi(text)).Bold().FontSize(fontSize).FontColor("#203A5C");
                break;
            }

            case "Paragraph":
            {
                var text = RegulatedTemplateSchema.Interpolate(node.Text ?? string.Empty, context);
                var container = body.Item().ShowEntire();
                if (node.IsEmphasized)
                {
                    container.Border(1).BorderColor("#CBD5E1").Background("#F8FAFC").Padding(7)
                        .Text(IsolateBidi(text)).Bold().FontSize(isA5 ? 8.8f : 9.3f).LineHeight(1.38f);
                }
                else
                {
                    container.Text(IsolateBidi(text)).FontSize(isA5 ? 9f : 9.5f).LineHeight(1.4f);
                }
                break;
            }

            case "Field":
            {
                var label = RegulatedTemplateSchema.Interpolate(node.Label ?? string.Empty, context);
                var value = RegulatedTemplateSchema.ResolveScalar(context, node.FieldKey ?? string.Empty);
                body.Item().ShowEntire().BorderBottom(0.5f).BorderColor("#E2E8F0").PaddingVertical(3).Row(r =>
                {
                    r.RelativeItem(2).Text(IsolateBidi(label)).Bold().FontColor("#334155");
                    var valueContainer = r.RelativeItem(3).AlignLeft();
                    var isLtr = IsStandaloneLtr(value);
                    if (isLtr) valueContainer = valueContainer.ContentFromLeftToRight();
                    valueContainer.Text(isLtr ? value : IsolateBidi(value)).FontColor("#0F172A");
                });
                break;
            }

            case "Table":
            {
                RenderTableNode(body, node, context, isA5);
                break;
            }

            case "List":
            {
                body.Item().ShowEntire().Column(listCol =>
                {
                    listCol.Spacing(3);
                    if (!string.IsNullOrWhiteSpace(node.Title))
                    {
                        var title = RegulatedTemplateSchema.Interpolate(node.Title, context);
                        listCol.Item().Text(IsolateBidi(title)).Bold().FontSize(10).FontColor("#203A5C");
                    }
                    foreach (var item in node.Items ?? Array.Empty<string>())
                    {
                        var resolved = RegulatedTemplateSchema.Interpolate(item, context);
                        listCol.Item().PaddingRight(6).Text(IsolateBidi($"• {resolved}")).FontSize(9).LineHeight(1.35f);
                    }
                });
                break;
            }

            case "Divider":
            {
                body.Item().PaddingVertical(3).LineHorizontal(0.75f).LineColor("#CBD5E1");
                break;
            }

            case "SignatureBlock":
            {
                var rightLabel = RegulatedTemplateSchema.Interpolate(node.RightLabel ?? "الموثّق وختم المكتب", context);
                var leftLabel = RegulatedTemplateSchema.Interpolate(node.LeftLabel ?? "تأشيرة المعني", context);
                var notaryName = RegulatedTemplateSchema.ResolveScalar(context, "office.notary");

                body.Item().PaddingTop(12).ShowEntire().Row(row =>
                {
                    row.RelativeItem().Border(0.75f).BorderColor("#CBD5E1").Padding(8).Column(c =>
                    {
                        c.Spacing(14);
                        c.Item().Text(IsolateBidi(rightLabel)).Bold().FontSize(9).AlignCenter();
                        if (node.ShowNotaryName && notaryName != "—")
                            c.Item().Text(IsolateBidi(notaryName)).FontSize(8.5f).FontColor("#475569").AlignCenter();
                    });
                    row.ConstantItem(16);
                    row.RelativeItem().Border(0.75f).BorderColor("#CBD5E1").Padding(8).Column(c =>
                    {
                        c.Spacing(14);
                        c.Item().Text(IsolateBidi(leftLabel)).Bold().FontSize(9).AlignCenter();
                    });
                });
                break;
            }
        }
    }

    private static void RenderTableNode(
        ColumnDescriptor body,
        TemplateComponentNode node,
        IReadOnlyDictionary<string, object?> context,
        bool isA5)
    {
        if (!string.IsNullOrWhiteSpace(node.Title))
        {
            var title = RegulatedTemplateSchema.Interpolate(node.Title, context);
            body.Item().PaddingTop(4).Text(IsolateBidi(title)).Bold().FontSize(isA5 ? 9.8f : 10.5f).FontColor("#203A5C");
        }

        var rows = new List<IReadOnlyDictionary<string, object?>>();
        if (!string.IsNullOrWhiteSpace(node.DatasetKey)
            && context.TryGetValue(node.DatasetKey, out var rawDataset)
            && rawDataset is System.Collections.IEnumerable enumerable)
        {
            foreach (var entry in enumerable)
            {
                if (entry is IReadOnlyDictionary<string, object?> dict)
                    rows.Add(dict);
            }
        }

        var cols = node.Columns ?? Array.Empty<TemplateTableColumn>();
        if (cols.Count == 0)
            return;

        body.Item().Table(table =>
        {
            table.ColumnsDefinition(def =>
            {
                foreach (var col in cols)
                {
                    if (col.FieldKey == "index")
                        def.ConstantColumn(28);
                    else if (col.FieldKey == "date")
                        def.ConstantColumn(68);
                    else if (col.IsNumeric)
                        def.RelativeColumn(1.2f);
                    else
                        def.RelativeColumn(1.5f);
                }
            });

            table.Header(header =>
            {
                static IContainer HeaderCell(IContainer c) =>
                    c.Background("#203A5C").Padding(4.5f).AlignMiddle();

                foreach (var col in cols)
                {
                    var text = header.Cell().Element(HeaderCell)
                        .Text(IsolateBidi(col.Header))
                        .Bold()
                        .FontSize(isA5 ? 8 : 8.5f)
                        .FontColor(Colors.White);
                    if (col.FieldKey == "index" || col.FieldKey == "date")
                        text.AlignCenter();
                    else if (col.IsNumeric)
                        text.AlignLeft();
                }
            });

            if (rows.Count == 0)
            {
                table.Cell().ColumnSpan((uint)cols.Count)
                    .BorderBottom(0.5f).BorderColor("#E2E8F0").Padding(8)
                    .Text("لا توجد صفوف مسجّلة في هذا الجدول حالياً.")
                    .FontSize(8.5f).FontColor("#64748B").AlignCenter();
                return;
            }

            for (var rIdx = 0; rIdx < rows.Count; rIdx++)
            {
                var rowDict = rows[rIdx];
                var bg = rIdx % 2 == 1 ? "#F8FAFC" : "#FFFFFF";

                foreach (var col in cols)
                {
                    var val = RegulatedTemplateSchema.ResolveScalar(rowDict, col.FieldKey);
                    var cell = table.Cell()
                        .BorderBottom(0.5f).BorderColor("#E2E8F0")
                        .Background(bg)
                        .Padding(4)
                        .AlignMiddle()
                        .ShowEntire();

                    var isLtr = IsStandaloneLtr(val);
                    if (isLtr) cell = cell.ContentFromLeftToRight();
                    var text = cell.Text(isLtr ? val : IsolateBidi(val)).FontSize(isA5 ? 8 : 8.5f);
                    if (col.FieldKey == "index" || col.FieldKey == "date")
                        text.AlignCenter();
                    else if (col.IsNumeric)
                        text.AlignLeft().Bold();
                }
            }
        });
    }

    // Keep standalone Latin/numeric values in an LTR paragraph, not merely an
    // isolate inside an RTL paragraph. In particular, grouped amounts can
    // otherwise be painted in reverse group order by the text engine.
    // Mixed-script and explicitly controlled values stay on the existing RTL path.
    internal static bool IsStandaloneLtr(string value)
    {
        var hasLtrCharacter = false;
        foreach (var ch in value)
        {
            if (ch is >= '0' and <= '9' or >= 'A' and <= 'Z' or >= 'a' and <= 'z'
                or >= '\u00C0' and <= '\u00D6' or >= '\u00D8' and <= '\u00F6'
                or >= '\u00F8' and <= '\u02AF')
            {
                hasLtrCharacter = true;
            }
            else if (char.IsLetterOrDigit(ch) || char.IsControl(ch) || char.IsSurrogate(ch)
                     || char.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.Format)
            {
                return false;
            }
        }
        return hasLtrCharacter;
    }

    /// <summary>
    /// Isolates Latin and numeric runs outside existing Unicode isolates. Existing
    /// LRI/RLI/FSI spans (including nested spans) are preserved verbatim.
    /// This is a heuristic, not a replacement for a bidirectional text engine.
    /// </summary>
    public static string IsolateBidi(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var result = new StringBuilder(input.Length);
        var plainStart = 0;
        var depth = 0;
        for (var i = 0; i < input.Length; i++)
        {
            var ch = input[i];
            if (ch is '\u2066' or '\u2067' or '\u2068')
            {
                if (depth == 0)
                {
                    AppendIsolatedRuns(result, input[plainStart..i]);
                    plainStart = i;
                }
                depth++;
            }
            else if (ch == '\u2069')
            {
                if (depth > 0 && --depth == 0)
                {
                    result.Append(input, plainStart, i - plainStart + 1);
                    plainStart = i + 1;
                }
                else if (depth == 0)
                {
                    // Preserve a stray PDI without allowing it to suppress later runs.
                    AppendIsolatedRuns(result, input[plainStart..i]);
                    result.Append(ch);
                    plainStart = i + 1;
                }
            }
        }

        if (depth > 0)
            result.Append(input, plainStart, input.Length - plainStart);
        else
            AppendIsolatedRuns(result, input[plainStart..]);
        return result.ToString();
    }

    private static void AppendIsolatedRuns(StringBuilder result, string text)
    {
        result.Append(EmbeddedLtrRunRegex().Replace(text, match => $"\u2066{match.Value}\u2069"));
    }
}
