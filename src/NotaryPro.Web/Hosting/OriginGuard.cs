namespace NotaryPro.Web.Hosting;

public enum OriginVerdict
{
    Allowed,
    Malformed,
    Rejected,
}

/// <summary>
/// Validates browser mutation origins against the effective request scheme,
/// host and port. Proxy headers are not an authority unless processed by
/// separately configured, trusted forwarded-header middleware.
/// </summary>
public static class OriginGuard
{
    public static OriginVerdict Evaluate(string? originHeader, string requestScheme, string requestAuthority)
    {
        if (string.IsNullOrWhiteSpace(originHeader))
            return OriginVerdict.Allowed; // Non-browser clients still require authentication.

        var originText = originHeader.Trim();
        if (string.Equals(originText, "null", StringComparison.OrdinalIgnoreCase))
            return OriginVerdict.Rejected;

        if (!Uri.TryCreate(originText, UriKind.Absolute, out var origin)
            || (origin.Scheme != Uri.UriSchemeHttp && origin.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrEmpty(origin.Host)
            || !string.IsNullOrEmpty(origin.UserInfo)
            || origin.AbsolutePath != "/"
            || !string.IsNullOrEmpty(origin.Query)
            || !string.IsNullOrEmpty(origin.Fragment))
        {
            return OriginVerdict.Malformed;
        }

        if (!Uri.TryCreate($"{requestScheme}://{requestAuthority}", UriKind.Absolute, out var request)
            || (request.Scheme != Uri.UriSchemeHttp && request.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrEmpty(request.Host)
            || !string.IsNullOrEmpty(request.UserInfo)
            || request.AbsolutePath != "/"
            || !string.IsNullOrEmpty(request.Query)
            || !string.IsNullOrEmpty(request.Fragment))
        {
            return OriginVerdict.Rejected;
        }

        return string.Equals(origin.Scheme, request.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(origin.IdnHost, request.IdnHost, StringComparison.OrdinalIgnoreCase)
            && origin.Port == request.Port
                ? OriginVerdict.Allowed
                : OriginVerdict.Rejected;
    }
}
