using System.Globalization;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Desktop;

internal static class BidiFormat
{
    private static readonly CultureInfo FrenchCulture = CultureInfo.GetCultureInfo("fr-FR");

    public static string Money(Money value) => Dinars(value.ToDinars());

    public static string Centimes(long centimes) => Dinars(centimes / 100m);

    public static string Dinars(decimal dinars) =>
        $"\u2066\u200E{dinars.ToString("N2", FrenchCulture)}\u200E\u2069";

    public static string? Dinars(decimal? dinars) =>
        dinars is decimal value ? Dinars(value) : null;

    public static string MoneyCurrency(Money value) => $"{Money(value)}\u00A0دج";

    public static string CentimesCurrency(long centimes) => $"{Centimes(centimes)}\u00A0دج";

    public static string Date(DateOnly date) =>
        $"\u2066\u200E{date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}\u200E\u2069";

    public static string Date(DateOnly? date) =>
        date is DateOnly d ? Date(d) : "—";

    public static string Timestamp(DateTimeOffset value) =>
        $"\u2066\u200E{value.ToString("dd/MM/yyyy\u00A0HH:mm", CultureInfo.InvariantCulture)}\u200E\u2069";

    public static string Ltr(string? value) =>
        string.IsNullOrWhiteSpace(value) || value == "—"
            ? value ?? "—"
            : $"\u2066\u200E{value}\u200E\u2069";
}
