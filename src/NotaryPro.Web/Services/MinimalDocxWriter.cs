using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace NotaryPro.Web.Services;

/// <summary>
/// Dependency-free DOCX (OOXML) writer for the document studio. Accepts the
/// controlled HTML subset produced by our templates (h1–h3, p, div, table, tr,
/// th, td, strong/b, em/i, u, br, ul/ol, li, hr) and emits a minimal
/// WordprocessingML package — no external NuGet packages required.
/// </summary>
public static partial class MinimalDocxWriter
{
    [GeneratedRegex(@"<[^>]+>|[^<]+", RegexOptions.CultureInvariant)]
    private static partial Regex TokenRegex();

    public static byte[] Build(string htmlFragment, string paperSize, string orientation)
    {
        ArgumentNullException.ThrowIfNull(htmlFragment);
        var body = BuildDocumentXml(htmlFragment, paperSize, orientation);
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, "[Content_Types].xml", ContentTypesXml);
            WriteEntry(archive, "_rels/.rels", RootRelsXml);
            WriteEntry(archive, "word/document.xml", body);
        }

        return memory.ToArray();
    }

    private static void WriteEntry(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(content);
    }

    private static string BuildDocumentXml(string html, string paperSize, string orientation)
    {
        var (width, height) = PageTwips(paperSize, orientation);
        var xml = new StringBuilder();
        xml.Append("""
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
<w:body>
""");

        var state = new ParseState();
        foreach (Match match in TokenRegex().Matches(html))
        {
            var token = match.Value;
            if (token.StartsWith('<'))
                HandleTag(xml, state, token);
            else
                AppendText(xml, state, token);
        }

        CloseParagraph(xml, state);
        FlushTableIfOpen(xml, state);

        xml.Append($"""
<w:sectPr><w:pgSz w:w="{width}" w:h="{height}"/><w:pgMar w:top="1134" w:right="1134" w:bottom="1134" w:left="1134" w:header="708" w:footer="708" w:gutter="0"/></w:sectPr>
</w:body>
</w:document>
""");
        return xml.ToString();
    }

    private static (string Width, string Height) PageTwips(string paperSize, string orientation)
    {
        var landscape = string.Equals(orientation, "Landscape", StringComparison.OrdinalIgnoreCase);
        var a5 = string.Equals(paperSize, "A5", StringComparison.OrdinalIgnoreCase);
        return (a5, landscape) switch
        {
            (true, false) => ("8391", "11906"),   // A5 portrait
            (true, true) => ("11906", "8391"),    // A5 landscape
            (false, true) => ("16838", "11906"),  // A4 landscape
            _ => ("11906", "16838")               // A4 portrait
        };
    }

    private static void HandleTag(StringBuilder xml, ParseState state, string token)
    {
        var closing = token.StartsWith("</", StringComparison.Ordinal);
        var nameStart = closing ? 2 : 1;
        var nameEnd = token.IndexOfAny([' ', '>', '/'], nameStart);
        var rawName = nameEnd > 0 ? token.Substring(nameStart, nameEnd - nameStart) : token.Substring(nameStart);
        var name = rawName.TrimEnd('/').ToLowerInvariant();

        switch (name)
        {
            case "h1":
            case "h2":
            case "h3":
                if (closing)
                {
                    CloseParagraph(xml, state);
                }
                else
                {
                    CloseParagraph(xml, state);
                    state.ParagraphOpen = true;
                    state.Centered = name == "h1";
                    state.Bold = true;
                    state.FontSize = name == "h1" ? 32 : name == "h2" ? 28 : 24;
                    state.SpacingAfter = 200;
                    OpenParagraph(xml, state);
                }
                break;

            case "p":
            case "div":
            case "li":
                if (closing)
                {
                    CloseParagraph(xml, state);
                }
                else
                {
                    CloseParagraph(xml, state);
                    if (state.InTable)
                        break; // block tags inside cells are ignored; cell text is buffered
                    state.ParagraphOpen = true;
                    state.Centered = false;
                    state.SpacingAfter = 120;
                    if (name == "li")
                    {
                        state.BulletPending = true;
                        state.IndentLeft = 360;
                    }
                    else
                    {
                        state.IndentLeft = 0;
                    }
                    OpenParagraph(xml, state);
                }
                break;

            case "br":
                if (!closing && !state.InTable)
                    AppendRun(xml, state, kindBr: true);
                break;

            case "strong":
            case "b":
                if (!state.InTable)
                    state.BoldDepth += closing ? -1 : 1;
                break;

            case "em":
            case "i":
                if (!state.InTable)
                    state.ItalicDepth += closing ? -1 : 1;
                break;

            case "u":
                if (!state.InTable)
                    state.UnderlineDepth += closing ? -1 : 1;
                break;

            case "table":
                if (closing)
                {
                    FlushTableIfOpen(xml, state);
                }
                else if (!state.InTable)
                {
                    CloseParagraph(xml, state);
                    state.InTable = true;
                    state.TableRows = new List<List<(bool Header, string Text)>>();
                    state.CurrentRow = null;
                }
                break;

            case "tr":
                if (state.InTable && !closing)
                {
                    state.CurrentRow = new List<(bool Header, string Text)>();
                }
                else if (state.InTable && closing && state.CurrentRow is not null)
                {
                    if (state.CurrentRow.Count > 0)
                        state.TableRows!.Add(state.CurrentRow);
                    state.CurrentRow = null;
                }
                break;

            case "th":
            case "td":
                if (state.InTable && !closing)
                {
                    state.InCell = true;
                    state.CellIsHeader = name == "th";
                    state.CellBuffer.Clear();
                }
                else if (state.InTable && closing && state.InCell)
                {
                    state.CurrentRow?.Add((state.CellIsHeader, Decode(state.CellBuffer.ToString())));
                    state.InCell = false;
                    state.CellBuffer.Clear();
                }
                break;

            case "hr":
                if (!closing && !state.InTable)
                {
                    CloseParagraph(xml, state);
                    xml.Append("""
<w:p><w:pPr><w:pBdr><w:bottom w:val="single" w:sz="6" w:space="1" w:color="94A3B8"/></w:pBdr><w:spacing w:after="120"/></w:pPr></w:p>
""");
                }
                break;
        }
    }

    private static void AppendText(StringBuilder xml, ParseState state, string rawText)
    {
        if (string.IsNullOrEmpty(rawText))
            return;

        if (state.InCell)
        {
            state.CellBuffer.Append(rawText);
            return;
        }

        if (state.InTable)
            return; // stray text between table rows is ignored

        var text = Decode(rawText);
        if (!state.ParagraphOpen)
        {
            state.ParagraphOpen = true;
            state.Centered = false;
            state.SpacingAfter = 120;
            state.IndentLeft = null;
            OpenParagraph(xml, state);
        }

        AppendRun(xml, state, text);
    }

    private static void AppendRun(StringBuilder xml, ParseState state, string? text = null, bool kindBr = false)
    {
        var bold = state.Bold || state.BoldDepth > 0;
        var italic = state.ItalicDepth > 0;
        var underline = state.UnderlineDepth > 0;

        xml.Append("<w:r><w:rPr>");
        if (bold) xml.Append("<w:b/><w:bCs/>");
        if (italic) xml.Append("<w:i/><w:iCs/>");
        if (underline) xml.Append("<w:u w:val=\"single\"/>");
        if (state.FontSize is int size) xml.Append($"<w:sz w:val=\"{size}\"/><w:szCs w:val=\"{size}\"/>");
        if (state.Rtl) xml.Append("<w:rtl/>");
        xml.Append("</w:rPr>");

        if (kindBr)
        {
            xml.Append("<w:br/>");
        }
        else
        {
            xml.Append("<w:t xml:space=\"preserve\">");
            xml.Append(Escape(text ?? string.Empty));
            xml.Append("</w:t>");
        }

        xml.Append("</w:r>");
    }

    private static void OpenParagraph(StringBuilder xml, ParseState state)
    {
        xml.Append("<w:p><w:pPr>");
        if (state.Rtl) xml.Append("<w:bidi/>");
        if (state.Centered) xml.Append("<w:jc w:val=\"center\"/>");
        if (state.SpacingAfter is int after) xml.Append($"<w:spacing w:after=\"{after}\"/>");
        if (state.IndentLeft is int indent) xml.Append($"<w:ind w:left=\"{indent}\"/>");
        xml.Append("</w:pPr>");
        if (state.BulletPending)
        {
            state.BulletPending = false;
            xml.Append("<w:r><w:rPr>");
            if (state.Rtl) xml.Append("<w:rtl/>");
            xml.Append("</w:rPr><w:t xml:space=\"preserve\">• </w:t></w:r>");
        }
    }

    private static void CloseParagraph(StringBuilder xml, ParseState state)
    {
        if (!state.ParagraphOpen)
            return;
        xml.Append("</w:p>");
        state.ParagraphOpen = false;
        state.Bold = false;
        state.FontSize = null;
        state.SpacingAfter = null;
        state.Centered = false;
        state.IndentLeft = null;
    }

    private static void FlushTableIfOpen(StringBuilder xml, ParseState state)
    {
        if (!state.InTable)
            return;

        CloseParagraph(xml, state);
        var rows = state.TableRows ?? new List<List<(bool Header, string Text)>>();

        xml.Append("""<w:tbl><w:tblPr><w:tblW w:w="5000" w:type="pct"/><w:tblLayout w:type="autofit"/><w:tblBorders><w:top w:val="single" w:sz="4" w:space="0" w:color="94A3B8"/><w:left w:val="single" w:sz="4" w:space="0" w:color="94A3B8"/><w:bottom w:val="single" w:sz="4" w:space="0" w:color="94A3B8"/><w:right w:val="single" w:sz="4" w:space="0" w:color="94A3B8"/><w:insideH w:val="single" w:sz="4" w:space="0" w:color="94A3B8"/><w:insideV w:val="single" w:sz="4" w:space="0" w:color="94A3B8"/></w:tblBorders></w:tblPr><w:tblGrid><w:gridCol w:w="2000"/><w:gridCol w:w="2000"/><w:gridCol w:w="2000"/><w:gridCol w:w="2000"/></w:tblGrid>""");

        foreach (var row in rows)
        {
            xml.Append("<w:tr>");
            foreach (var (header, text) in row)
            {
                xml.Append("<w:tc><w:tcPr><w:tcW w:w=\"0\" w:type=\"auto\"/>");
                if (header)
                    xml.Append("<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"203A5C\"/>");
                xml.Append("</w:tcPr>");
                xml.Append("<w:p><w:pPr><w:bidi/><w:jc w:val=\"center\"/></w:pPr><w:r><w:rPr>");
                if (header) xml.Append("<w:b/><w:bCs/>");
                if (header) xml.Append("<w:color w:val=\"FFFFFF\"/>");
                if (state.Rtl) xml.Append("<w:rtl/>");
                xml.Append("</w:rPr><w:t xml:space=\"preserve\">");
                xml.Append(Escape(text));
                xml.Append("</w:t></w:r></w:p></w:tc>");
            }
            xml.Append("</w:tr>");
        }

        xml.Append("</w:tbl><w:p><w:pPr><w:spacing w:after=\"0\"/></w:pPr></w:p>");

        state.InTable = false;
        state.TableRows = null;
        state.CurrentRow = null;
        state.InCell = false;
        state.CellBuffer.Clear();
    }

    private static string Decode(string value) => System.Net.WebUtility.HtmlDecode(value);

    private static string Escape(string value) => value
        .Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal)
        .Replace("\"", "&quot;", StringComparison.Ordinal);

    private sealed class ParseState
    {
        public bool ParagraphOpen;
        public bool Centered;
        public bool Bold;
        public int BoldDepth;
        public int ItalicDepth;
        public int UnderlineDepth;
        public int? FontSize;
        public int? SpacingAfter;
        public int? IndentLeft;
        public bool BulletPending;
        public bool Rtl = true;
        public bool InTable;
        public List<List<(bool Header, string Text)>>? TableRows;
        public List<(bool Header, string Text)>? CurrentRow;
        public bool InCell;
        public bool CellIsHeader;
        public readonly StringBuilder CellBuffer = new();
    }

    private const string ContentTypesXml = """
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>
""";

    private const string RootRelsXml = """
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>
""";
}
