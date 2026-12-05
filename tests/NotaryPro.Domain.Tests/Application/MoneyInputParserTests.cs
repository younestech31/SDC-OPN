using System.Globalization;
using NotaryPro.Application.Workspace;

namespace NotaryPro.Domain.Tests.Application;

public sealed class MoneyInputParserTests
{
    [Theory]
    [InlineData("1250", 1250.00)]
    [InlineData("1250,50", 1250.50)]
    [InlineData("1250.50", 1250.50)]
    [InlineData("٠٫٥٠", 0.50)]
    [InlineData("۱۲٫۵۰", 12.50)]
    public void TryParsePositiveDinars_AcceptsUnambiguousPositiveAmounts(
        string input,
        decimal expected)
    {
        Assert.True(MoneyInputParser.TryParsePositiveDinars(input, out var actual));
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0")]
    [InlineData("0,00")]
    [InlineData("-10,00")]
    [InlineData("+10,00")]
    [InlineData("1,200")]
    [InlineData("1.234")]
    [InlineData("1,234.56")]
    [InlineData("1.234,56")]
    [InlineData("1 200")]
    [InlineData("1 200")]
    [InlineData("1٬200")]
    [InlineData("12,,5")]
    [InlineData("12.5,0")]
    [InlineData("12,")]
    [InlineData(",50")]
    [InlineData("1250.755")]
    [InlineData("1250,755")]
    [InlineData("1 250,50 DZD")]
    public void TryParsePositiveDinars_RejectsAmbiguousOrInvalidInput(string input)
    {
        Assert.False(MoneyInputParser.TryParsePositiveDinars(input, out var amount));
        Assert.Equal(0m, amount);
    }

    [Theory]
    [InlineData("0", 0.00)]
    [InlineData("0,00", 0.00)]
    [InlineData("1250,50", 1250.50)]
    [InlineData("٠٫٠٠", 0.00)]
    public void TryParseNonNegativeDinars_AcceptsZeroAndPositiveDocumentedAmounts(
        string input,
        decimal expected)
    {
        Assert.True(MoneyInputParser.TryParseNonNegativeDinars(input, out var actual));
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData("1,234")]
    [InlineData("1 000")]
    public void TryParseNonNegativeDinars_RejectsNegativeOrAmbiguousInput(string input)
    {
        Assert.False(MoneyInputParser.TryParseNonNegativeDinars(input, out var amount));
        Assert.Equal(0m, amount);
    }

    [Fact]
    public void TryParsePositiveDinars_IsIndependentOfCurrentCulture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Assert.True(MoneyInputParser.TryParsePositiveDinars("1250.50", out var frenchInput));
            Assert.Equal(1250.50m, frenchInput);

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-DZ");
            Assert.True(MoneyInputParser.TryParsePositiveDinars("١٢٥٠٫٥٠", out var arabicInput));
            Assert.Equal(1250.50m, arabicInput);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
