using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace NotaryPro.Web.Hosting;

/// <summary>
/// Configures explicit, loopback-scoped forwarded-header trust when running behind
/// a local TLS-terminating reverse proxy (e.g., Google AI Studio / Cloud Run nginx).
/// Disabled by default for standalone Windows / local desktop execution.
/// </summary>
public static class ProxyTrustConfiguration
{
    public const string TrustLoopbackProxyVariable = "SDC_OPN_TRUST_LOOPBACK_PROXY";
    public const string TrustedHostsVariable = "SDC_OPN_TRUSTED_HOSTS";

    public static bool ShouldTrustLoopbackProxy(Func<string, string?>? getEnv = null)
    {
        var readEnv = getEnv ?? Environment.GetEnvironmentVariable;
        var explicitFlag = readEnv(TrustLoopbackProxyVariable)?.Trim();

        if (!string.IsNullOrEmpty(explicitFlag))
        {
            if (explicitFlag.Equals("1", StringComparison.OrdinalIgnoreCase)
                || explicitFlag.Equals("true", StringComparison.OrdinalIgnoreCase)
                || explicitFlag.Equals("yes", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (explicitFlag.Equals("0", StringComparison.OrdinalIgnoreCase)
                || explicitFlag.Equals("false", StringComparison.OrdinalIgnoreCase)
                || explicitFlag.Equals("no", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        // Hosted Google AI Studio / Cloud Run preview containers run nginx on loopback
        // in front of Kestrel with TLS terminated upstream.
        return !string.IsNullOrWhiteSpace(readEnv("APPLET_ID"))
            && (!string.IsNullOrWhiteSpace(readEnv("NGINX_PORT"))
                || !string.IsNullOrWhiteSpace(readEnv("K_SERVICE")));
    }

    public static ForwardedHeadersOptions BuildForwardedHeadersOptions(Func<string, string?>? getEnv = null)
    {
        var readEnv = getEnv ?? Environment.GetEnvironmentVariable;

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost,
            ForwardLimit = 1,
            RequireHeaderSymmetry = false,
        };

        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        options.KnownProxies.Add(IPAddress.Loopback);
        options.KnownProxies.Add(IPAddress.IPv6Loopback);

        var trustedHosts = readEnv(TrustedHostsVariable);
        if (!string.IsNullOrWhiteSpace(trustedHosts))
        {
            foreach (var rawHost in trustedHosts.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!string.IsNullOrWhiteSpace(rawHost))
                {
                    options.AllowedHosts.Add(rawHost);
                }
            }
        }

        return options;
    }
}
