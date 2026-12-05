using System.Globalization;

namespace NotaryPro.Domain.ValueObjects;

/// <summary>
/// Represents a signed amount in Algerian dinars, stored as whole centimes.
/// It does not decide tax rates, tariff rules, or rounding policies.
/// </summary>
public readonly record struct Money
{
    public const decimal CentimesPerDinar = 100m;

    private Money(long centimes) => Centimes = centimes;

    public long Centimes { get; }

    public static Money Zero => new(0);

    public static Money FromCentimes(long centimes) => new(centimes);

    public static Money FromDinars(decimal dinars)
    {
        var scaled = checked(dinars * CentimesPerDinar);

        if (decimal.Truncate(scaled) != scaled)
        {
            throw new ArgumentOutOfRangeException(
                nameof(dinars),
                dinars,
                "The amount cannot contain fractions smaller than one centime.");
        }

        return new Money(checked((long)scaled));
    }

    public decimal ToDinars() => Centimes / CentimesPerDinar;

    public static Money operator +(Money left, Money right) =>
        new(checked(left.Centimes + right.Centimes));

    public static Money operator -(Money left, Money right) =>
        new(checked(left.Centimes - right.Centimes));

    public static bool operator >(Money left, Money right) => left.Centimes > right.Centimes;
    public static bool operator <(Money left, Money right) => left.Centimes < right.Centimes;
    public static bool operator >=(Money left, Money right) => left.Centimes >= right.Centimes;
    public static bool operator <=(Money left, Money right) => left.Centimes <= right.Centimes;

    public override string ToString() =>
        ToDinars().ToString("N2", CultureInfo.InvariantCulture);
}
