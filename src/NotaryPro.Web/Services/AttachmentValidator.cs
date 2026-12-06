using System.Security.Cryptography;
using System.Text;

namespace NotaryPro.Web.Services;

/// <summary>
/// Validation controls for incoming attachments (SEC-06 — enforced at the
/// API/workflow layer, never in low-level repositories): linked-type whitelist,
/// sanitized display names (user input never becomes a storage path), content
/// type whitelist with magic-byte verification, size limits, and SHA-256.
/// </summary>
public static class AttachmentValidator
{
    public const int MaxSizeBytes = 25 * 1024 * 1024; // 25 MB per attachment

    public static readonly IReadOnlySet<string> AllowedLinkedTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "party",
        "file",
        "movement",
        "loan_cheque",
        "deposit",
        "promoter_batch",
        "promoter_cheque",
        "document",
    };

    private static readonly IReadOnlyDictionary<string, string> AllowedContentTypes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["application/pdf"] = "pdf",
            ["image/png"] = "png",
            ["image/jpeg"] = "jpeg",
            ["image/webp"] = "webp",
        };

    public static ValidatedAttachment Validate(
        string? linkedType,
        string? linkedId,
        string? fileName,
        string? contentType,
        string? contentBase64)
    {
        var normalizedLinkedType = (linkedType ?? string.Empty).Trim();
        if (!AllowedLinkedTypes.Contains(normalizedLinkedType))
        {
            throw new ArgumentException(
                "نوع الربط للمرفق غير مسموح؛ الأنواع المدعومة: party, file, movement, loan_cheque, deposit, promoter_batch, promoter_cheque, document.");
        }

        var normalizedLinkedId = (linkedId ?? string.Empty).Trim();
        if (normalizedLinkedId.Length == 0 || normalizedLinkedId.Length > 80)
            throw new ArgumentException("مرجع الكيان المرتبط بالمرفق مطلوب ولا يتجاوز 80 محارف.");
        if (normalizedLinkedId.Any(char.IsControl))
            throw new ArgumentException("مرجع الكيان المرتبط لا يحتوي محارف تحكم.");

        var normalizedContentType = (contentType ?? string.Empty).Trim();
        if (!AllowedContentTypes.TryGetValue(normalizedContentType, out var expectedKind))
            throw new ArgumentException("نوع الملف غير مسموح؛ المسموح: PDF أو PNG أو JPEG أو WebP.");

        byte[] content;
        try
        {
            content = Convert.FromBase64String((contentBase64 ?? string.Empty).Trim());
        }
        catch (FormatException)
        {
            throw new ArgumentException("محتوى المرفق ليس بيانات Base64 صالحة.");
        }

        if (content.Length == 0)
            throw new ArgumentException("محتوى المرفق فارغ.");
        if (content.Length > MaxSizeBytes)
        {
            throw new ArgumentException(
                $"حجم المرفق يتجاوز الحد الأقصى {MaxSizeBytes / (1024 * 1024)} ميغابايت.");
        }

        if (!MatchesMagicBytes(content, expectedKind))
        {
            throw new ArgumentException(
                "محتوى المرفق لا يطابق النوع المعلن (فشل التحقق من بصمة الملف).");
        }

        var sanitizedFileName = SanitizeFileName(fileName);
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(content));
        return new ValidatedAttachment(
            sanitizedFileName,
            NormalizeContentType(normalizedContentType),
            content,
            content.Length,
            sha256);
    }

    /// <summary>
    /// Display-name sanitization: the last path segment only, control and
    /// separator characters removed, bounded length. Never used as a storage path.
    /// </summary>
    public static string SanitizeFileName(string? fileName)
    {
        var trimmed = (fileName ?? string.Empty).Trim();
        var lastSegment = trimmed
            .Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries)
            .LastOrDefault() ?? string.Empty;

        var builder = new StringBuilder(Math.Min(lastSegment.Length, 120));
        foreach (var ch in lastSegment)
        {
            if (builder.Length >= 120)
                break;
            if (char.IsControl(ch))
                continue;
            builder.Append(ch);
        }

        // Trim only trailing dots — a leading dot is kept and prefixed so a
        // hidden-file style name is never presented as such.
        var sanitized = builder.ToString().Trim().TrimEnd('.');
        if (sanitized.Length == 0)
            return "attachment";
        return sanitized.StartsWith('.') ? $"file{sanitized}" : sanitized;
    }

    private static string NormalizeContentType(string contentType) =>
        contentType.ToLowerInvariant() switch
        {
            "image/jpg" => "image/jpeg",
            var value => value,
        };

    private static bool MatchesMagicBytes(byte[] content, string kind)
    {
        switch (kind)
        {
            case "pdf":
                return StartsWithAscii(content, "%PDF-");
            case "png":
                return content.Length >= 8
                    && content[0] == 0x89 && content[1] == 0x50 && content[2] == 0x4E && content[3] == 0x47
                    && content[4] == 0x0D && content[5] == 0x0A && content[6] == 0x1A && content[7] == 0x0A;
            case "jpeg":
                return content.Length >= 3 && content[0] == 0xFF && content[1] == 0xD8 && content[2] == 0xFF;
            case "webp":
                return content.Length >= 12
                    && StartsWithAscii(content, "RIFF")
                    && content[8] == (byte)'W' && content[9] == (byte)'E'
                    && content[10] == (byte)'B' && content[11] == (byte)'P';
            default:
                return false;
        }
    }

    private static bool StartsWithAscii(byte[] content, string prefix)
    {
        if (content.Length < prefix.Length)
            return false;
        for (var i = 0; i < prefix.Length; i++)
        {
            if (content[i] != prefix[i])
                return false;
        }

        return true;
    }
}

public sealed record ValidatedAttachment(
    string FileName,
    string ContentType,
    byte[] Content,
    long SizeBytes,
    string Sha256);
