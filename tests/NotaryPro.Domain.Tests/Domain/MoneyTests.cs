using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Domain.Tests.Domain;

public sealed class MoneyTests
{
    [Theory]
    [InlineData(0.01, 1)]
    [InlineData(1.25, 125)]
    [InlineData(1250.50, 125050)]
    [InlineData(1000000.00, 100000000)]
    public void FromDinars_StoresWholeCentimes(decimal dinars, long expectedCentimes)
    {
        var amount = Money.FromDinars(dinars);

        Assert.Equal(expectedCentimes, amount.Centimes);
        Assert.Equal(dinars, amount.ToDinars());
    }

    [Fact]
    public void FromDinars_RejectsFractionsSmallerThanOneCentime()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Money.FromDinars(0.001m));
    }

    [Fact]
    public void Addition_UsesCheckedInt64Arithmetic()
    {
        var maximum = Money.FromCentimes(long.MaxValue);
        var one = Money.FromCentimes(1);

        Assert.Throws<OverflowException>(() => _ = maximum + one);
    }

    [Fact]
    public void Money_PreservesNegativeValuesForExplicitAdjustments()
    {
        var adjustment = Money.FromCentimes(-25);

        Assert.Equal(-0.25m, adjustment.ToDinars());
    }
}
