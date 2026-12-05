using System.Net;
using System.Text.RegularExpressions;

namespace NotaryPro.Web.Services;

/// <summary>
/// Tiny mustache-style renderer for document templates:
///   {{path.to.value}}        — HTML-escaped scalar (missing → "—")
///   {{#each path}}…{{/each}} — iterate a list of dictionaries; inside the loop
///                               "{{index}}" is the 1-based row number.
/// </summary>
public static partial class DocumentTemplateRenderer
{
    [GeneratedRegex(@"\{\{#each\s+([a-zA-Z0-9_.]+)\s*\}\}([\s\S]*?)\{\{/each\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex EachBlockRegex();

    [GeneratedRegex(@"\{\{\s*([a-zA-Z0-9_.@]+)\s*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderRegex();

    public static string Render(string bodyHtml, IReadOnlyDictionary<string, object?> context)
    {
        ArgumentNullException.ThrowIfNull(bodyHtml);
        ArgumentNullException.ThrowIfNull(context);

        var withLoops = EachBlockRegex().Replace(bodyHtml, match =>
        {
            var path = match.Groups[1].Value;
            var inner = match.Groups[2].Value;
            if (!TryResolve(context, path, out var value) || value is not IEnumerable<object?> items)
                return string.Empty;

            var rows = new List<string>();
            var index = 1;
            foreach (var item in items)
            {
                var scope = new Dictionary<string, object?>(context);
                if (item is IReadOnlyDictionary<string, object?> itemDict)
                {
                    foreach (var pair in itemDict)
                        scope[pair.Key] = pair.Value;
                }

                scope["@index"] = index;
                scope["index"] = index;
                rows.Add(PlaceholderRegex().Replace(inner, ph => ResolveScalar(scope, ph.Groups[1].Value)));
                index++;
            }

            return string.Join(Environment.NewLine, rows);
        });

        return PlaceholderRegex().Replace(withLoops, ph => ResolveScalar(context, ph.Groups[1].Value));
    }

    /// <summary>Wraps a rendered fragment in the A4 print shell with the office header.</summary>
    public static string WrapFullPage(
        string renderedBody,
        IReadOnlyDictionary<string, object?> officeContext,
        string documentTitle,
        string paperSize,
        string orientation)
    {
        var landscape = string.Equals(orientation, "Landscape", StringComparison.OrdinalIgnoreCase);
        var a5 = string.Equals(paperSize, "A5", StringComparison.OrdinalIgnoreCase);

        const string shell = """
<!DOCTYPE html>
<html lang="ar" dir="rtl">
<head>
<meta charset="utf-8" />
<title>__TITLE__</title>
<style>
  @page { size: __PAPER__ __ORIENT__; margin: 12mm; }
  * { box-sizing: border-box; }
  body { margin: 0; background: #EEF1F5; font-family: "IBM Plex Sans Arabic", "Segoe UI", Tahoma, sans-serif; color: #1F2937; }
  .doc-sheet { width: 210mm; min-height: 297mm; margin: 16px auto; background: #fff; padding: 14mm 16mm; box-shadow: 0 2px 10px rgba(15,23,42,.12); }
  .doc-sheet.landscape { width: 297mm; min-height: 210mm; }
  .doc-sheet.paper-a5 { width: 148mm; min-height: 210mm; }
  .doc-sheet.landscape.paper-a5 { width: 210mm; min-height: 148mm; }
  .doc-header { border-bottom: 3px solid #203A5C; padding-bottom: 8px; margin-bottom: 14px; display: flex; justify-content: space-between; gap: 12px; font-size: 12px; color: #475569; }
  .doc-header .office-name { font-size: 16px; font-weight: 700; color: #1F2937; }
  .doc-header .meta { text-align: left; line-height: 1.7; }
  .doc-footer { margin-top: 18px; border-top: 1px solid #CBD5E1; padding-top: 6px; font-size: 11px; color: #64748B; display: flex; justify-content: space-between; }
  h1.doc-title { font-size: 20px; text-align: center; margin: 6px 0 10px; color: #203A5C; }
  h2 { font-size: 16px; color: #203A5C; margin: 12px 0 6px; }
  h3 { font-size: 14px; margin: 10px 0 4px; }
  p { font-size: 13px; line-height: 1.9; margin: 6px 0; }
  .doc-subtitle { text-align: center; color: #475569; }
  .doc-lead { font-size: 14px; line-height: 2.1; }
  .doc-sign { margin-top: 28px; text-align: left; font-weight: 600; }
  .doc-note { font-size: 11px; color: #64748B; }
  .doc-totals { background: #F8FAFC; border: 1px solid #E2E8F0; border-radius: 8px; padding: 8px 12px; }
  table.doc-table { width: 100%; border-collapse: collapse; margin: 10px 0; font-size: 12px; }
  table.doc-table th, table.doc-table td { border: 1px solid #94A3B8; padding: 6px 8px; text-align: center; }
  table.doc-table thead th { background: #203A5C; color: #fff; font-weight: 600; }
  table.doc-table tbody tr:nth-child(even) { background: #F8FAFC; }
  table.doc-amounts th { background: #EEF2F7; color: #1F2937; width: 45%; }
  table.doc-amounts td { text-align: left; font-weight: 700; }
  td.num, .num { font-variant-numeric: tabular-nums; direction: ltr; unicode-bidi: embed; }
  ul { padding-right: 20px; }
  @media print {
    body { background: #fff; }
    .doc-sheet { margin: 0; padding: 0; box-shadow: none; width: auto; min-height: auto; }
    .no-print { display: none !important; }
  }
</style>
</head>
<body>
<div class="doc-sheet __PAGE__ __SIZE__">
  <header class="doc-header">
    <div>
      <div class="office-name">__OFFICE_NAME__</div>
      <div>الموثق: __NOTARY__</div>
    </div>
    <div class="meta">
      الولاية: __WILAYA__<br />
      رقم التعريف الجبائي: __TAX_ID__<br />
      __ADDRESS__
    </div>
  </header>
  <main>
__BODY__
  </main>
  <footer class="doc-footer">
    <span>صدر من نظام ComptaOPN المحلي — __GENERATED_ON__</span>
    <span class="no-print">معاينة قابلة للطباعة</span>
  </footer>
</div>
</body>
</html>
""";

        return shell
            .Replace("__TITLE__", Encode(documentTitle), StringComparison.Ordinal)
            .Replace("__PAPER__", paperSize, StringComparison.Ordinal)
            .Replace("__ORIENT__", orientation, StringComparison.Ordinal)
            .Replace("__PAGE__", landscape ? "landscape" : "portrait", StringComparison.Ordinal)
            .Replace("__SIZE__", a5 ? "paper-a5" : "paper-a4", StringComparison.Ordinal)
            .Replace("__OFFICE_NAME__", Encode(Scalar(officeContext, "office.name")), StringComparison.Ordinal)
            .Replace("__NOTARY__", Encode(Scalar(officeContext, "office.notary")), StringComparison.Ordinal)
            .Replace("__WILAYA__", Encode(Scalar(officeContext, "office.wilaya")), StringComparison.Ordinal)
            .Replace("__TAX_ID__", Encode(Scalar(officeContext, "office.taxId")), StringComparison.Ordinal)
            .Replace("__ADDRESS__", Encode(Scalar(officeContext, "office.address")), StringComparison.Ordinal)
            .Replace("__GENERATED_ON__", Encode(Scalar(officeContext, "generatedOn")), StringComparison.Ordinal)
            .Replace("__BODY__", renderedBody, StringComparison.Ordinal);
    }

    private static string Encode(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

    private static string ResolveScalar(IReadOnlyDictionary<string, object?> scope, string path)
    {
        if (path is "@index" or "index")
            return scope.TryGetValue(path, out var idx) ? Encode(Convert.ToString(idx)) : "—";
        if (!TryResolve(scope, path, out var value) || value is null)
            return "—";
        return Encode(FormatValue(value));
    }

    private static string Scalar(IReadOnlyDictionary<string, object?> context, string path) =>
        TryResolve(context, path, out var value) && value is not null ? FormatValue(value) : string.Empty;

    private static string FormatValue(object? value) => value switch
    {
        null => string.Empty,
        string text => text,
        bool flag => flag ? "نعم" : "لا",
        _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty
    };

    private static bool TryResolve(
        IReadOnlyDictionary<string, object?> context,
        string path,
        out object? value)
    {
        value = context;
        var segments = path.Split('.');
        for (var i = 0; i < segments.Length; i++)
        {
            if (value is not IReadOnlyDictionary<string, object?> current
                || !current.TryGetValue(segments[i], out value))
            {
                value = null;
                return false;
            }
        }

        return true;
    }
}
