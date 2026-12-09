using System.Globalization;

namespace NotaryPro.Web.Hosting;

/// <summary>
/// Resolves the session idle lifetime from COMPTA_SESSION_TTL (a positive
/// TimeSpan such as "00:08:00"). The default keeps the reviewed 8-hour window;
/// invalid or non-positive values fail startup instead of silently weakening
/// or breaking session policy (SEC-02).
/// </summary>
public static class SessionLifetimeConfiguration
{
    public const string VariableName = "COMPTA_SESSION_TTL";

    public static readonly TimeSpan Default = TimeSpan.FromHours(8);

    public static TimeSpan Resolve(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
            return Default;

        if (!TimeSpan.TryParse(configured.Trim(), CultureInfo.InvariantCulture, out var parsed))
            throw new InvalidOperationException(
                $"{VariableName} must be a positive TimeSpan such as \"00:08:00\"; received \"{configured}\".");

        if (parsed <= TimeSpan.Zero)
            throw new InvalidOperationException(
                $"{VariableName} must be greater than zero; received \"{configured}\".");

        return parsed;
    }
}
