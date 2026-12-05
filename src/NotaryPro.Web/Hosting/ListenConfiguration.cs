using System.Globalization;

namespace NotaryPro.Web.Hosting;

/// <summary>
/// Resolves the Kestrel listen URL (SEC-01).
/// Default is loopback-only (127.0.0.1) so a local install never exposes the
/// encrypted database UI to the network by accident. Binding to all interfaces
/// requires the explicit SDC_OPN_LISTEN_NETWORK opt-in (1/true/yes).
/// An explicit ASPNETCORE_URLS always wins (handled by the caller).
/// </summary>
public static class ListenConfiguration
{
    public const string NetworkFlagVariable = "SDC_OPN_LISTEN_NETWORK";
    public const int DefaultPort = 3000;

    public static bool IsNetworkListenEnabled(string? flag) =>
        flag is not null &&
        (flag.Equals("1", StringComparison.OrdinalIgnoreCase) ||
         flag.Equals("true", StringComparison.OrdinalIgnoreCase) ||
         flag.Equals("yes", StringComparison.OrdinalIgnoreCase));

    public static int ResolvePort(string? portText) =>
        int.TryParse(portText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) && port is > 0 and <= 65535
            ? port
            : DefaultPort;

    public static string ResolveUrl(string? portText, string? networkFlag)
    {
        var host = IsNetworkListenEnabled(networkFlag) ? "0.0.0.0" : "127.0.0.1";
        return $"http://{host}:{ResolvePort(portText)}";
    }
}
