using Microsoft.AspNetCore.Http.Features;

namespace NotaryPro.Web.Hosting;

/// <summary>
/// Keeps the normal HTTP request limit bounded while allowing only the two
/// JSON/Base64 upload endpoints the wire size their decoded payload requires.
/// This middleware must run before minimal-API body binding starts reading.
/// </summary>
public sealed class RequestBodySizeLimitMiddleware(RequestDelegate next)
{
    private const long MiB = 1024L * 1024L;

    /// <summary>
    /// Ordinary API requests stay small. This is enough for all regular JSON
    /// operations and leaves large payloads to their explicitly bounded routes.
    /// </summary>
    public const long DefaultRequestBodyLimitBytes = 40L * MiB;

    /// <summary>
    /// The attachment validator permits 25 MiB decoded. Base64 expands that to
    /// about 33.34 MiB, plus the surrounding JSON object.
    /// </summary>
    public const long AttachmentRequestBodyLimitBytes = 36L * MiB;

    /// <summary>
    /// Restore currently accepts at most 64 MiB decoded. Base64 expands a
    /// 64 MiB payload to 85.34 MiB; 90 MiB leaves bounded room for JSON fields.
    /// </summary>
    public const long RestoreRequestBodyLimitBytes = 90L * MiB;

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var limit = ResolveRequestBodyLimit(context.Request.Method, context.Request.Path.Value);
        if (limit is long maximumBytes
            && context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } feature)
        {
            feature.MaxRequestBodySize = maximumBytes;
        }

        await next(context);
    }

    /// <summary>
    /// Returns an endpoint-specific override, or null to retain Kestrel's
    /// bounded application-wide default.
    /// </summary>
    public static long? ResolveRequestBodyLimit(string method, string? path)
    {
        if (!HttpMethods.IsPost(method))
            return null;

        if (string.Equals(path, "/api/backup/restore", StringComparison.OrdinalIgnoreCase))
            return RestoreRequestBodyLimitBytes;

        if (string.Equals(path, "/api/attachments", StringComparison.OrdinalIgnoreCase))
            return AttachmentRequestBodyLimitBytes;

        return null;
    }
}
