namespace NotaryPro.Web.Hosting;

public enum OriginVerdict
{
    /// <summary>No Origin header (non-browser client) or a trusted same-site origin.</summary>
    Allowed,

    /// <summary>Origin header present but not an absolute URI.</summary>
    Malformed,

    /// <summary>Cross-site, opaque ("null"), or otherwise untrusted origin.</summary>
    Rejected,
}

/// <summary>
/// CSRF Origin evaluation for mutating /api requests (SEC-02).
/// Extracted from Program.cs as a pure function so the rules are unit-testable.
/// A request is allowed when: no Origin header is present (session token is
/// still required), the origin authority/host matches the request host (or a
/// trusted X-Forwarded-Host), or a development environment receives a
/// loopback origin. An explicit "null" origin (sandboxed/opaque contexts) is
/// never trusted for mutations.
/// </summary>
public static class OriginGuard
{
    public static OriginVerdict Evaluate(
        string? originHeader,
        string requestAuthority,
        string requestHost,
        string? forwardedHostHeader,
        bool allowLoopbackDevelopmentHosts)
    {
        if (string.IsNullOrWhiteSpace(originHeader))
            return OriginVerdict.Allowed;

        var originText = originHeader.Trim();
        if (string.Equals(originText, "null", StringComparison.OrdinalIgnoreCase))
            return OriginVerdict.Rejected;

        if (!Uri.TryCreate(originText, UriKind.Absolute, out var originUri))
            return OriginVerdict.Malformed;

        // Only web origins can be same-site; javascript:/data:/file: etc. are malformed for CSRF purposes.
        if (!string.Equals(originUri.Scheme, "http", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(originUri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
        {
            return OriginVerdict.Malformed;
        }

        if (string.Equals(originUri.Authority, requestAuthority, StringComparison.OrdinalIgnoreCase))
            return OriginVerdict.Allowed;

        if (string.Equals(originUri.Host, requestHost, StringComparison.OrdinalIgnoreCase))
            return OriginVerdict.Allowed;

        if (!string.IsNullOrWhiteSpace(forwardedHostHeader))
        {
            var forwardedHosts = forwardedHostHeader.Split(
                ',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            foreach (var forwardedHost in forwardedHosts)
            {
                if (string.Equals(originUri.Authority, forwardedHost, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(originUri.Host, forwardedHost.Split(':')[0], StringComparison.OrdinalIgnoreCase))
                {
                    return OriginVerdict.Allowed;
                }
            }
        }

        if (allowLoopbackDevelopmentHosts
            && (string.Equals(originUri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
                || string.Equals(originUri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase)))
        {
            return OriginVerdict.Allowed;
        }

        return OriginVerdict.Rejected;
    }
}
