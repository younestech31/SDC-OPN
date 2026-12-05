using System.Globalization;
using System.Text;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Web.Services;

public static class WebInputParser
{
    public static Money ParsePositiveMoney(string? raw, string fieldLabel)
    {
        var stripped = StripFormattingSpaces(raw);
        if (!MoneyInputParser.TryParsePositiveDinars(stripped, out var dinars))
            throw new ArgumentException($"قيمة {fieldLabel} غير صالحة؛ يجب إدخال مبلغ موجب بالدينار برقمين عشريين على الأكثر.");

        return Money.FromDinars(dinars);
    }

    public static Money ParseNonNegativeMoney(string? raw, string fieldLabel)
    {
        var stripped = StripFormattingSpaces(raw);
        if (!MoneyInputParser.TryParseNonNegativeDinars(stripped, out var dinars))
            throw new ArgumentException($"قيمة {fieldLabel} غير صالحة؛ يجب إدخال مبلغ غير سالب بالدينار برقمين عشريين على الأكثر.");

        return Money.FromDinars(dinars);
    }

    public static Money ParseSignedMoney(string? raw, string fieldLabel)
    {
        var stripped = StripFormattingSpaces(raw);
        if (string.IsNullOrEmpty(stripped))
            throw new ArgumentException($"قيمة {fieldLabel} مطلوبة.");

        var negative = false;
        if (stripped[0] is '-' or '+')
        {
            negative = stripped[0] == '-';
            stripped = stripped[1..];
        }

        if (!MoneyInputParser.TryParseNonNegativeDinars(stripped, out var dinars))
            throw new ArgumentException($"قيمة {fieldLabel} غير صالحة؛ يجب إدخال مبلغ رقمي بالدينار برقمين عشريين على الأكثر.");

        return Money.FromDinars(negative ? -dinars : dinars);
    }

    public static decimal ParsePositiveDinarsDecimal(string? raw, string fieldLabel)
    {
        var stripped = StripFormattingSpaces(raw);
        if (!MoneyInputParser.TryParsePositiveDinars(stripped, out var dinars))
            throw new ArgumentException($"قيمة {fieldLabel} غير صالحة؛ يجب إدخال مبلغ موجب بالدينار برقمين عشريين على الأكثر.");

        return dinars;
    }

    public static DateOnly ParseRequiredDate(string? raw, string fieldLabel)
    {
        var trimmed = raw?.Trim();
        if (string.IsNullOrEmpty(trimmed)
            || !DateOnly.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            || date == DateOnly.MinValue)
        {
            throw new ArgumentException($"تاريخ {fieldLabel} غير صالح (الصيغة المطلوبة: YYYY-MM-DD).");
        }

        return date;
    }

    public static DateOnly? ParseOptionalDate(string? raw, string fieldLabel)
    {
        var trimmed = raw?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return null;

        return ParseRequiredDate(trimmed, fieldLabel);
    }

    public static Guid ParseRequiredGuid(string? raw, string fieldLabel)
    {
        var trimmed = raw?.Trim();
        if (string.IsNullOrEmpty(trimmed)
            || !Guid.TryParse(trimmed, out var id)
            || id == Guid.Empty)
        {
            throw new ArgumentException($"معرّف {fieldLabel} مطلوب أو غير صالح.");
        }

        return id;
    }

    public static Guid? ParseOptionalGuid(string? raw, string fieldLabel)
    {
        var trimmed = raw?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return null;

        return ParseRequiredGuid(trimmed, fieldLabel);
    }

    public static Guid ParseCandidateKeyGuid(string rawKey)
    {
        var trimmed = rawKey?.Trim() ?? string.Empty;
        var colonIndex = trimmed.IndexOf(':', StringComparison.Ordinal);
        var guidPortion = colonIndex >= 0 ? trimmed[(colonIndex + 1)..] : trimmed;
        return ParseRequiredGuid(guidPortion, "البند المؤهل");
    }

    public static TEnum ParseRequiredEnum<TEnum>(string? raw, string fieldLabel)
        where TEnum : struct, Enum
    {
        var trimmed = raw?.Trim();
        if (string.IsNullOrEmpty(trimmed)
            || !Enum.TryParse<TEnum>(trimmed, ignoreCase: true, out var parsed)
            || !Enum.IsDefined(parsed))
        {
            throw new ArgumentException($"قيمة {fieldLabel} غير مدعومة: '{raw}'.");
        }

        return parsed;
    }

    public static TEnum? ParseOptionalEnum<TEnum>(string? raw, string fieldLabel)
        where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        return ParseRequiredEnum<TEnum>(raw, fieldLabel);
    }

    private static string? StripFormattingSpaces(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return raw;

        var builder = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim())
        {
            if (ch is ' ' or '\u00A0' or '\u202F' or '\u066C'
                or '\u200E' or '\u200F'
                or (>= '\u202A' and <= '\u202E')
                or (>= '\u2066' and <= '\u2069'))
            {
                continue;
            }

            builder.Append(ch == '\u2212' ? '-' : ch);
        }

        return builder.ToString();
    }
}
