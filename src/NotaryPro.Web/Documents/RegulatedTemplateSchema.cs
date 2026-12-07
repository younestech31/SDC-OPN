using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace NotaryPro.Web.Documents;

public sealed record AllowedScalarFieldSpec(string Key, string Label);

public sealed record AllowedDatasetColumnSpec(string Key, string Header, bool IsNumeric);

public sealed record AllowedDatasetSpec(
    string DatasetKey,
    string Label,
    IReadOnlyList<AllowedDatasetColumnSpec> Columns);

public sealed record DocumentTypeSpec(
    string DocumentType,
    string DisplayName,
    string DefaultCategory,
    string SourceEntityType,
    bool RequiresTargetId,
    bool RequiresAccountCode,
    string DefaultPaperSize,
    string DefaultOrientation,
    IReadOnlyList<AllowedScalarFieldSpec> AllowedFields,
    IReadOnlyList<AllowedDatasetSpec> AllowedDatasets);

public sealed record TemplateTableColumn(
    string Header,
    string FieldKey,
    bool IsNumeric);

public sealed record TemplateComponentNode
{
    public string Kind { get; init; } = string.Empty;
    public string? Title { get; init; }
    public string? Subtitle { get; init; }
    public bool ShowOfficeMeta { get; init; } = true;
    public bool ShowIssueMeta { get; init; } = true;
    public int Level { get; init; } = 2;
    public string? Text { get; init; }
    public bool IsEmphasized { get; init; }
    public string? Label { get; init; }
    public string? FieldKey { get; init; }
    public string? DatasetKey { get; init; }
    public IReadOnlyList<TemplateTableColumn>? Columns { get; init; }
    public IReadOnlyList<string>? Items { get; init; }
    public string? RightLabel { get; init; }
    public string? LeftLabel { get; init; }
    public bool ShowNotaryName { get; init; } = true;
}

public sealed record ParsedTemplateSchema(
    string DocumentType,
    DocumentTypeSpec Spec,
    IReadOnlyList<TemplateComponentNode> Components,
    string NormalizedJson);

/// <summary>
/// Regulated JSON AST schema and strict allowlist validator for document
/// templates (DOC-03). Eliminates raw HTML/scripts and binds every template
/// tightly to one declared document type and its approved fields/datasets.
/// </summary>
public static partial class RegulatedTemplateSchema
{
    public const int MaxJsonLength = 100_000;
    public const int MaxComponentCount = 60;
    public const int MaxTableColumns = 12;
    public const int MaxListItems = 25;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
        MaxDepth = 16
    };

    [GeneratedRegex(@"\{\{\s*([a-zA-Z0-9_.]+)\s*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderRegex();

    [GeneratedRegex(@"(javascript\s*:|data\s*:text/html|vbscript\s*:|on[a-z]+\s*=)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnsafeProtocolOrEventRegex();

    private static readonly IReadOnlyList<AllowedScalarFieldSpec> CommonOfficeFields =
    [
        new("office.name", "اسم مكتب التوثيق"),
        new("office.notary", "اسم الموثّق"),
        new("office.wilaya", "الولاية"),
        new("office.taxId", "رقم التعريف الجبائي"),
        new("office.address", "عنوان المكتب"),
        new("generatedOn", "تاريخ التوليد (يوم/شهر/سنة)"),
        new("generatedAt", "تاريخ وساعة التوليد UTC")
    ];

    private static readonly IReadOnlyDictionary<string, DocumentTypeSpec> Specs =
        new Dictionary<string, DocumentTypeSpec>(StringComparer.OrdinalIgnoreCase)
        {
            ["client-statement"] = new(
                "client-statement",
                "كشف حساب زبون",
                "Statement",
                "party",
                RequiresTargetId: true,
                RequiresAccountCode: false,
                "A4",
                "Portrait",
                [
                    .. CommonOfficeFields,
                    new("party.name", "اسم الزبون"),
                    new("party.type", "صفة الزبون"),
                    new("totals.allocations", "إجمالي التخصيصات"),
                    new("totals.payments", "إجمالي الدفعات"),
                    new("totals.corrections", "تصحيحات عكسية"),
                    new("totals.balance", "الرصيد المستحق")
                ],
                [
                    new("entries", "جدول القيود المحاسبية للزبون",
                    [
                        new("index", "#", true),
                        new("date", "التاريخ", true),
                        new("type", "النوع", false),
                        new("amount", "المبلغ (دج)", true),
                        new("reference", "المرجع", false),
                        new("file", "الملف", false),
                        new("notes", "ملاحظات", false)
                    ])
                ]),

            ["file-statement"] = new(
                "file-statement",
                "كشف حساب ملف توثيق",
                "Statement",
                "file",
                RequiresTargetId: true,
                RequiresAccountCode: false,
                "A4",
                "Portrait",
                [
                    .. CommonOfficeFields,
                    new("file.reference", "مرجع الملف"),
                    new("file.title", "عنوان الملف"),
                    new("file.openedOn", "تاريخ فتح الملف"),
                    new("file.status", "حالة الملف"),
                    new("totals.allocations", "إجمالي التخصيصات"),
                    new("totals.payments", "إجمالي الدفعات"),
                    new("totals.balance", "الرصيد المستحق")
                ],
                [
                    new("entries", "جدول العمليات المسجّلة على الملف",
                    [
                        new("index", "#", true),
                        new("date", "التاريخ", true),
                        new("party", "الزبون", false),
                        new("type", "النوع", false),
                        new("amount", "المبلغ (دج)", true),
                        new("reference", "المرجع", false)
                    ])
                ]),

            ["treasury-statement"] = new(
                "treasury-statement",
                "كشف حساب الخزينة (OPN / SDC)",
                "Statement",
                "treasury_account",
                RequiresTargetId: false,
                RequiresAccountCode: true,
                "A4",
                "Landscape",
                [
                    .. CommonOfficeFields,
                    new("account.code", "رمز الحساب (OPN / SDC)"),
                    new("account.label", "تسمية الحساب"),
                    new("account.balance", "الرصيد المرحّل الحالي")
                ],
                [
                    new("entries", "سجل القيود المرحّلة",
                    [
                        new("index", "#", true),
                        new("date", "التاريخ", true),
                        new("direction", "الاتجاه", false),
                        new("amount", "المبلغ (دج)", true),
                        new("balance", "الرصيد الجاري (دج)", true),
                        new("paymentMethod", "وسيلة الدفع", false),
                        new("reference", "المرجع", false),
                        new("evidence", "الإثبات", false)
                    ])
                ]),

            ["balance-letter"] = new(
                "balance-letter",
                "خطاب تأكيد رصيد",
                "Letter",
                "party",
                RequiresTargetId: true,
                RequiresAccountCode: false,
                "A4",
                "Portrait",
                [
                    .. CommonOfficeFields,
                    new("party.name", "اسم الزبون"),
                    new("party.type", "صفة الزبون"),
                    new("totals.allocations", "إجمالي التخصيصات"),
                    new("totals.payments", "إجمالي الدفعات"),
                    new("totals.corrections", "تصحيحات عكسية"),
                    new("totals.balance", "الرصيد المستحق")
                ],
                []),

            ["promoter-report"] = new(
                "promoter-report",
                "تقرير دفعة المرقي العقاري",
                "Report",
                "promoter_batch",
                RequiresTargetId: true,
                RequiresAccountCode: false,
                "A4",
                "Portrait",
                [
                    .. CommonOfficeFields,
                    new("batch.promoter", "اسم المرقي العقاري"),
                    new("batch.period", "فترة الدفعة"),
                    new("batch.status", "حالة الدفعة"),
                    new("batch.total", "الإجمالي المعتمد للدفعة"),
                    new("cheque.number", "رقم الشيك"),
                    new("cheque.date", "تاريخ الشيك"),
                    new("cheque.status", "حالة الشيك")
                ],
                [
                    new("lines", "جدول البنود المعتمدة ضمن الدفعة",
                    [
                        new("index", "#", true),
                        new("file", "الملف", false),
                        new("client", "الزبون", false),
                        new("source", "المصدر", false),
                        new("date", "التاريخ", true),
                        new("amount", "المبلغ المعتمد (دج)", true)
                    ])
                ]),

            ["deposit-notice"] = new(
                "deposit-notice",
                "إشعار وديعة خزينة",
                "Notice",
                "deposit",
                RequiresTargetId: true,
                RequiresAccountCode: false,
                "A5",
                "Portrait",
                [
                    .. CommonOfficeFields,
                    new("deposit.reference", "مرجع الوديعة"),
                    new("deposit.file", "ملف التوثيق"),
                    new("deposit.depositor", "المودع"),
                    new("deposit.original", "المبلغ الأصلي"),
                    new("deposit.tax", "الضريبة الموثّقة"),
                    new("deposit.net", "المبلغ الصافي"),
                    new("deposit.status", "حالة الوديعة")
                ],
                [])
        };

    public static IReadOnlyList<DocumentTypeSpec> ListDocumentTypes() =>
        Specs.Values.ToArray();

    public static IReadOnlyList<DocumentTypeSpec> AllSpecs =>
        Specs.Values.ToArray();

    public static DocumentTypeSpec RequireSpec(string documentType)
    {
        if (string.IsNullOrWhiteSpace(documentType))
            throw new InvalidOperationException("نوع الوثيقة مطلوب.");
        var key = documentType.Trim().ToLowerInvariant();
        if (!Specs.TryGetValue(key, out var spec))
        {
            throw new InvalidOperationException(
                $"نوع وثيقة غير مدعوم: {documentType}. الأنواع المعتمدة: {string.Join(", ", Specs.Keys)}.");
        }

        return spec;
    }

    public static bool TryGetSpec(string documentType, out DocumentTypeSpec? spec)
    {
        if (string.IsNullOrWhiteSpace(documentType))
        {
            spec = null;
            return false;
        }
        return Specs.TryGetValue(documentType.Trim().ToLowerInvariant(), out spec);
    }

    public static ParsedTemplateSchema ParseAndValidate(string documentType, string componentsJson)
    {
        var spec = RequireSpec(documentType);
        if (string.IsNullOrWhiteSpace(componentsJson))
            throw new InvalidOperationException("بنية مكوّنات القالب (JSON) مطلوبة.");
        if (componentsJson.Length > MaxJsonLength)
            throw new InvalidOperationException($"بنية القالب تتجاوز الحد الأقصى المسموح ({MaxJsonLength:N0} حرف).");

        List<TemplateComponentNode>? rawNodes;
        try
        {
            rawNodes = JsonSerializer.Deserialize<List<TemplateComponentNode>>(componentsJson, JsonOptions);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("صيغة JSON لمكوّنات القالب غير صالحة.");
        }

        if (rawNodes is null || rawNodes.Count == 0)
            throw new InvalidOperationException("يجب أن يحتوي القالب على مكوّن واحد على الأقل.");
        if (rawNodes.Count > MaxComponentCount)
            throw new InvalidOperationException($"عدد مكوّنات القالب يتجاوز الحد الأقصى ({MaxComponentCount}).");

        var allowedFieldKeys = new HashSet<string>(
            spec.AllowedFields.Select(f => f.Key), StringComparer.Ordinal);
        var allowedDatasets = spec.AllowedDatasets.ToDictionary(
            d => d.DatasetKey,
            d => new HashSet<string>(d.Columns.Select(c => c.Key), StringComparer.Ordinal),
            StringComparer.Ordinal);

        var normalizedNodes = new List<TemplateComponentNode>(rawNodes.Count);
        foreach (var node in rawNodes)
        {
            if (node is null || string.IsNullOrWhiteSpace(node.Kind))
                throw new InvalidOperationException("كل مكوّن في القالب يجب أن يحدد الخاصية kind.");

            var kind = node.Kind.Trim();
            switch (kind)
            {
                case "Header":
                {
                    var title = RequireSafeText(node.Title, "عنوان الترويسة", maxLength: 200, allowedFieldKeys);
                    var subtitle = OptionalSafeText(node.Subtitle, "العنوان الفرعي للترويسة", maxLength: 300, allowedFieldKeys);
                    normalizedNodes.Add(new TemplateComponentNode
                    {
                        Kind = "Header",
                        Title = title,
                        Subtitle = subtitle,
                        ShowOfficeMeta = node.ShowOfficeMeta,
                        ShowIssueMeta = node.ShowIssueMeta
                    });
                    break;
                }

                case "Heading":
                {
                    if (node.Level is < 1 or > 3)
                        throw new InvalidOperationException("مستوى العنوان يجب أن يكون 1 أو 2 أو 3.");
                    var text = RequireSafeText(node.Text, "نص العنوان", maxLength: 240, allowedFieldKeys);
                    normalizedNodes.Add(new TemplateComponentNode
                    {
                        Kind = "Heading",
                        Level = node.Level,
                        Text = text
                    });
                    break;
                }

                case "Paragraph":
                {
                    var text = RequireSafeText(node.Text, "نص الفقرة", maxLength: 4000, allowedFieldKeys);
                    normalizedNodes.Add(new TemplateComponentNode
                    {
                        Kind = "Paragraph",
                        Text = text,
                        IsEmphasized = node.IsEmphasized
                    });
                    break;
                }

                case "Field":
                case "FieldCallout":
                {
                    var label = RequireSafeText(node.Label, "تسمية الحقل", maxLength: 160, allowedFieldKeys);
                    var fieldKey = RequireAllowedFieldKey(node.FieldKey, allowedFieldKeys, spec.DocumentType);
                    normalizedNodes.Add(new TemplateComponentNode
                    {
                        Kind = "Field",
                        Label = label,
                        FieldKey = fieldKey
                    });
                    break;
                }

                case "Table":
                {
                    var title = OptionalSafeText(node.Title, "عنوان الجدول", maxLength: 200, allowedFieldKeys);
                    var datasetKey = (node.DatasetKey ?? string.Empty).Trim();
                    if (!allowedDatasets.TryGetValue(datasetKey, out var allowedCols))
                    {
                        var available = allowedDatasets.Count == 0
                            ? "لا توجد جداول مدعومة لهذا النوع"
                            : string.Join(", ", allowedDatasets.Keys);
                        throw new InvalidOperationException(
                            $"مجموعة البيانات '{datasetKey}' غير مسموح بها في نوع الوثيقة '{spec.DocumentType}'. المتاح: {available}.");
                    }

                    if (node.Columns is null || node.Columns.Count == 0)
                        throw new InvalidOperationException("يجب أن يحتوي مكوّن الجدول على عمود واحد على الأقل.");
                    if (node.Columns.Count > MaxTableColumns)
                        throw new InvalidOperationException($"عدد أعمدة الجدول يتجاوز الحد الأقصى ({MaxTableColumns}).");

                    var normalizedCols = new List<TemplateTableColumn>(node.Columns.Count);
                    foreach (var col in node.Columns)
                    {
                        var header = RequireSafeText(col.Header, "عنوان عمود الجدول", maxLength: 100, allowedFieldKeys);
                        var colFieldKey = (col.FieldKey ?? string.Empty).Trim();
                        if (!allowedCols.Contains(colFieldKey))
                        {
                            throw new InvalidOperationException(
                                $"عمود الجدول '{colFieldKey}' غير مسموح في جدول '{datasetKey}' لنوع الوثيقة '{spec.DocumentType}'.");
                        }
                        normalizedCols.Add(new TemplateTableColumn(header, colFieldKey, col.IsNumeric));
                    }

                    normalizedNodes.Add(new TemplateComponentNode
                    {
                        Kind = "Table",
                        Title = title,
                        DatasetKey = datasetKey,
                        Columns = normalizedCols
                    });
                    break;
                }

                case "List":
                {
                    var title = OptionalSafeText(node.Title, "عنوان القائمة", maxLength: 200, allowedFieldKeys);
                    if (node.Items is null || node.Items.Count == 0)
                        throw new InvalidOperationException("يجب أن تحتوي القائمة على بند واحد على الأقل.");
                    if (node.Items.Count > MaxListItems)
                        throw new InvalidOperationException($"عدد بنود القائمة يتجاوز الحد الأقصى ({MaxListItems}).");

                    var normalizedItems = new List<string>(node.Items.Count);
                    foreach (var item in node.Items)
                        normalizedItems.Add(RequireSafeText(item, "بند القائمة", maxLength: 500, allowedFieldKeys));

                    normalizedNodes.Add(new TemplateComponentNode
                    {
                        Kind = "List",
                        Title = title,
                        Items = normalizedItems
                    });
                    break;
                }

                case "Divider":
                {
                    normalizedNodes.Add(new TemplateComponentNode { Kind = "Divider" });
                    break;
                }

                case "SignatureBlock":
                {
                    var rightLabel = OptionalSafeText(node.RightLabel, "تسمية التوقيع الأيمن", maxLength: 120, allowedFieldKeys)
                        ?? "الموثّق وختم المكتب";
                    var leftLabel = OptionalSafeText(node.LeftLabel, "تسمية التوقيع الأيسر", maxLength: 120, allowedFieldKeys)
                        ?? "تأشيرة المعني";
                    normalizedNodes.Add(new TemplateComponentNode
                    {
                        Kind = "SignatureBlock",
                        RightLabel = rightLabel,
                        LeftLabel = leftLabel,
                        ShowNotaryName = node.ShowNotaryName
                    });
                    break;
                }

                case "Footer":
                {
                    var text = RequireSafeText(node.Text, "نص التذييل", maxLength: 500, allowedFieldKeys);
                    normalizedNodes.Add(new TemplateComponentNode
                    {
                        Kind = "Footer",
                        Text = text
                    });
                    break;
                }

                default:
                    throw new InvalidOperationException(
                        $"نوع المكوّن '{kind}' غير معتمد. المكوّنات المعتمدة: Header, Heading, Paragraph, Field, Table, List, Divider, SignatureBlock, Footer.");
            }
        }

        var normalizedJson = JsonSerializer.Serialize(normalizedNodes, JsonOptions);
        return new ParsedTemplateSchema(spec.DocumentType, spec, normalizedNodes, normalizedJson);
    }

    private static string RequireAllowedFieldKey(
        string? rawKey,
        HashSet<string> allowedFieldKeys,
        string documentType)
    {
        var key = (rawKey ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(key) || !allowedFieldKeys.Contains(key))
        {
            throw new InvalidOperationException(
                $"الحقل '{key}' غير مسموح به لنوع الوثيقة '{documentType}'.");
        }
        return key;
    }

    private static string RequireSafeText(
        string? value,
        string fieldLabel,
        int maxLength,
        HashSet<string> allowedFieldKeys)
    {
        var text = OptionalSafeText(value, fieldLabel, maxLength, allowedFieldKeys);
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidOperationException($"{fieldLabel} مطلوب.");
        return text;
    }

    private static string? OptionalSafeText(
        string? value,
        string fieldLabel,
        int maxLength,
        HashSet<string> allowedFieldKeys)
    {
        if (value is null)
            return null;

        var trimmed = value.Trim();
        if (trimmed.Length == 0)
            return null;
        if (trimmed.Length > maxLength)
            throw new InvalidOperationException($"{fieldLabel} يتجاوز الطول الأقصى ({maxLength} حرفاً).");

        // Reject raw HTML tags, brackets, or script-like payloads strictly (DOC-03).
        if (trimmed.Contains('<') || trimmed.Contains('>') || UnsafeProtocolOrEventRegex().IsMatch(trimmed))
        {
            throw new InvalidOperationException(
                $"{fieldLabel} يحتوي على وسوم أو صيغ غير مسموح بها؛ القوالب المهيكلة تقبل النص الصافي ومتغيرات الحقول المعتمدة فقط.");
        }

        // Validate placeholders and ensure no malformed/unclosed braces slip past regex.
        var withoutValid = PlaceholderRegex().Replace(trimmed, match =>
        {
            var token = match.Groups[1].Value;
            if (!allowedFieldKeys.Contains(token))
            {
                throw new InvalidOperationException(
                    $"المتغير '{{{{{token}}}}}' غير مسموح به لهذا النوع من الوثائق.");
            }
            return string.Empty;
        });

        if (withoutValid.Contains("{{", StringComparison.Ordinal)
            || withoutValid.Contains("}}", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"{fieldLabel} يحتوي على صيغة متغير غير مكتملة '{{{{...}}}}'.");
        }

        return trimmed;
    }

    public static string Interpolate(string template, IReadOnlyDictionary<string, object?> context)
    {
        if (string.IsNullOrEmpty(template))
            return string.Empty;

        return PlaceholderRegex().Replace(template, match =>
        {
            var path = match.Groups[1].Value;
            return ResolveScalar(context, path);
        });
    }

    public static string ResolveScalar(IReadOnlyDictionary<string, object?> context, string path)
    {
        if (!TryResolve(context, path, out var value) || value is null)
            return "—";

        var formatted = value switch
        {
            string s => s,
            bool flag => flag ? "نعم" : "لا",
            _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty
        };

        return string.IsNullOrWhiteSpace(formatted) ? "—" : formatted;
    }

    public static bool TryResolve(
        IReadOnlyDictionary<string, object?> context,
        string path,
        out object? value)
    {
        value = context;
        if (string.IsNullOrWhiteSpace(path))
        {
            value = null;
            return false;
        }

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

    public static string GetDefaultComponentsJson(string documentType)
    {
        var spec = RequireSpec(documentType);
        return spec.DocumentType switch
        {
            "client-statement" =>
                """[{"kind":"Header","title":"كشف حساب زبون","subtitle":"الزبون: {{party.name}} ({{party.type}})","showOfficeMeta":true,"showIssueMeta":true},{"kind":"Field","label":"اسم الزبون","fieldKey":"party.name"},{"kind":"Field","label":"إجمالي التخصيصات (دج)","fieldKey":"totals.allocations"},{"kind":"Field","label":"إجمالي الدفعات (دج)","fieldKey":"totals.payments"},{"kind":"Field","label":"الرصيد المستحق (دج)","fieldKey":"totals.balance"},{"kind":"Table","title":"سجل القيود المحاسبية للزبون","datasetKey":"entries","columns":[{"header":"#","fieldKey":"index","isNumeric":true},{"header":"التاريخ","fieldKey":"date","isNumeric":true},{"header":"النوع","fieldKey":"type","isNumeric":false},{"header":"المبلغ (دج)","fieldKey":"amount","isNumeric":true},{"header":"المرجع","fieldKey":"reference","isNumeric":false},{"header":"الملف","fieldKey":"file","isNumeric":false}]},{"kind":"Footer","text":"صدر هذا الكشف آلياً من النظام المعتمد بتاريخ {{generatedOn}}."}]""",
            "file-statement" =>
                """[{"kind":"Header","title":"كشف حساب ملف توثيق","subtitle":"الملف: {{file.reference}} — {{file.title}}","showOfficeMeta":true,"showIssueMeta":true},{"kind":"Field","label":"مرجع الملف","fieldKey":"file.reference"},{"kind":"Field","label":"تاريخ الفتح","fieldKey":"file.openedOn"},{"kind":"Field","label":"حالة الملف","fieldKey":"file.status"},{"kind":"Field","label":"الرصيد المستحق (دج)","fieldKey":"totals.balance"},{"kind":"Table","title":"العمليات المسجّلة على الملف","datasetKey":"entries","columns":[{"header":"#","fieldKey":"index","isNumeric":true},{"header":"التاريخ","fieldKey":"date","isNumeric":true},{"header":"الزبون","fieldKey":"party","isNumeric":false},{"header":"النوع","fieldKey":"type","isNumeric":false},{"header":"المبلغ (دج)","fieldKey":"amount","isNumeric":true},{"header":"المرجع","fieldKey":"reference","isNumeric":false}]},{"kind":"Footer","text":"إجمالي التخصيصات: {{totals.allocations}} دج — إجمالي الدفعات: {{totals.payments}} دج — الرصيد: {{totals.balance}} دج"}]""",
            "treasury-statement" =>
                """[{"kind":"Header","title":"كشف حساب الخزينة — {{account.label}}","subtitle":"الرصيد المرحّل الحالي: {{account.balance}} دج","showOfficeMeta":true,"showIssueMeta":true},{"kind":"Field","label":"رمز الحساب","fieldKey":"account.code"},{"kind":"Field","label":"الرصيد المرحّل (دج)","fieldKey":"account.balance"},{"kind":"Table","title":"سجل القيود المرحّلة","datasetKey":"entries","columns":[{"header":"#","fieldKey":"index","isNumeric":true},{"header":"التاريخ","fieldKey":"date","isNumeric":true},{"header":"الاتجاه","fieldKey":"direction","isNumeric":false},{"header":"المبلغ (دج)","fieldKey":"amount","isNumeric":true},{"header":"الرصيد الجاري (دج)","fieldKey":"balance","isNumeric":true},{"header":"وسيلة الدفع","fieldKey":"paymentMethod","isNumeric":false},{"header":"المرجع","fieldKey":"reference","isNumeric":false},{"header":"الإثبات","fieldKey":"evidence","isNumeric":false}]},{"kind":"Footer","text":"يعرض هذا الكشف القيود المرحّلة فقط ضمن حساب {{account.code}} المستقل."}]""",
            "balance-letter" =>
                """[{"kind":"Header","title":"خطاب تأكيد رصيد","subtitle":"مكتب التوثيق — ولاية {{office.wilaya}}","showOfficeMeta":true,"showIssueMeta":true},{"kind":"Paragraph","text":"نشهد نحن {{office.notary}}، الموثّق ب{{office.wilaya}}، أن السيد(ة) {{party.name}} لديه(لها) لدى حسابات مكتبنا الرصيد المفصّل أدناه حتى تاريخ {{generatedOn}}."},{"kind":"Field","label":"إجمالي التخصيصات (دج)","fieldKey":"totals.allocations"},{"kind":"Field","label":"إجمالي الدفعات (دج)","fieldKey":"totals.payments"},{"kind":"Field","label":"تصحيحات عكسية (دج)","fieldKey":"totals.corrections"},{"kind":"Field","label":"الرصيد المستحق (دج)","fieldKey":"totals.balance"},{"kind":"SignatureBlock","rightLabel":"الموثّق وختم المكتب","leftLabel":"تأشيرة المعني","showNotaryName":true},{"kind":"Footer","text":"حُرّر هذا الخطاب بناءً على طلب المعني بتاريخ {{generatedOn}} للاستعمال الرسمي."}]""",
            "promoter-report" =>
                """[{"kind":"Header","title":"تقرير دفعة المرقي العقاري","subtitle":"المرقي: {{batch.promoter}} — الفترة: {{batch.period}}","showOfficeMeta":true,"showIssueMeta":true},{"kind":"Field","label":"حالة الدفعة","fieldKey":"batch.status"},{"kind":"Field","label":"الإجمالي المعتمد للدفعة (دج)","fieldKey":"batch.total"},{"kind":"Field","label":"رقم الشيك","fieldKey":"cheque.number"},{"kind":"Field","label":"تاريخ الشيك","fieldKey":"cheque.date"},{"kind":"Field","label":"حالة الشيك","fieldKey":"cheque.status"},{"kind":"Table","title":"البنود المعتمدة ضمن الدفعة","datasetKey":"lines","columns":[{"header":"#","fieldKey":"index","isNumeric":true},{"header":"الملف","fieldKey":"file","isNumeric":false},{"header":"الزبون","fieldKey":"client","isNumeric":false},{"header":"المصدر","fieldKey":"source","isNumeric":false},{"header":"التاريخ","fieldKey":"date","isNumeric":true},{"header":"المبلغ المعتمد (دج)","fieldKey":"amount","isNumeric":true}]},{"kind":"SignatureBlock","rightLabel":"الموثّق وختم المكتب","leftLabel":"توقيع المرقي المستفيد","showNotaryName":true},{"kind":"Footer","text":"الإجمالي المعتمد للدفعة: {{batch.total}} دج — شيك رقم {{cheque.number}}."}]""",
            _ =>
                """[{"kind":"Header","title":"إشعار وديعة خزينة","subtitle":"مرجع الوديعة: {{deposit.reference}}","showOfficeMeta":true,"showIssueMeta":true},{"kind":"Field","label":"مرجع الوديعة","fieldKey":"deposit.reference"},{"kind":"Field","label":"ملف التوثيق","fieldKey":"deposit.file"},{"kind":"Field","label":"المودع","fieldKey":"deposit.depositor"},{"kind":"Field","label":"المبلغ الأصلي (دج)","fieldKey":"deposit.original"},{"kind":"Field","label":"الضريبة الموثّقة (دج)","fieldKey":"deposit.tax"},{"kind":"Field","label":"المبلغ الصافي (دج)","fieldKey":"deposit.net"},{"kind":"Field","label":"حالة الوديعة","fieldKey":"deposit.status"},{"kind":"SignatureBlock","rightLabel":"الموثّق وختم المكتب","leftLabel":"تأشيرة المودع","showNotaryName":true},{"kind":"Footer","text":"أُعدّ هذا الإشعار رسمياً بتاريخ {{generatedOn}} في حدود الصلاحيات القانونية للمكتب."}]"""
        };
    }
}
