using System.Globalization;
using System.Text;

namespace NotaryPro.Application.Workspace;

/// <summary>
/// Parses positive dinar amounts without accepting thousands separators.
/// A single comma, full stop, or Arabic decimal separator may be used as
/// the decimal mark; one or two fractional digits are allowed.
/// </summary>
public static class MoneyInputParser
{
    public static bool TryParsePositiveDinars(string? input, out decimal amount) =>
        TryParseDinars(input, allowZero: false, out amount);

    public static bool TryParseNonNegativeDinars(string? input, out decimal amount) =>
        TryParseDinars(input, allowZero: true, out amount);

    private static bool TryParseDinars(string? input, bool allowZero, out decimal amount)
    {
        amount = 0m;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var value = input.Trim();
        var normalized = new StringBuilder(value.Length);
        var hasDecimalSeparator = false;
        var integerDigits = 0;
        var fractionalDigits = 0;

        foreach (var character in value)
        {
            if (TryNormalizeDigit(character, out var digit))
            {
                normalized.Append(digit);
                if (hasDecimalSeparator)
                    fractionalDigits++;
                else
                    integerDigits++;
                continue;
            }

            if (character is ',' or '.' or '\u066B')
            {
                if (hasDecimalSeparator || integerDigits == 0)
                    return false;

                hasDecimalSeparator = true;
                normalized.Append('.');
                continue;
            }

            return false;
        }

        if (integerDigits == 0 || (hasDecimalSeparator && fractionalDigits is < 1 or > 2))
            return false;

        if (!decimal.TryParse(
                normalized.ToString(),
                NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out amount))
        {
            amount = 0m;
            return false;
        }

        if (allowZero ? amount < 0m : amount <= 0m)
        {
            amount = 0m;
            return false;
        }

        return true;
    }

    private static bool TryNormalizeDigit(char character, out char normalized)
    {
        if (character is >= '0' and <= '9')
        {
            normalized = character;
            return true;
        }

        if (character is >= '\u0660' and <= '\u0669')
        {
            normalized = (char)('0' + character - '\u0660');
            return true;
        }

        if (character is >= '\u06F0' and <= '\u06F9')
        {
            normalized = (char)('0' + character - '\u06F0');
            return true;
        }

        normalized = default;
        return false;
    }
}
