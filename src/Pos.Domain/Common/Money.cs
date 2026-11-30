namespace Pos.Domain.Common;

/// <summary>
/// An amount of money in whole cents. Arithmetic that can produce fractions of a cent is not offered here; a fractional
/// result becomes Money through one of the two roundings: <see cref="RoundToNearestCent"/> for pricing steps,
/// <see cref="RoundDownToCent"/> for sharing an amount between split parts.
/// </summary>
public readonly record struct Money
{
    /// <summary>Decimal places of an amount: whole cents.</summary>
    public const int DecimalPlaces = 2;

    private const decimal ZeroAtCentScale = 0.00m;

    public decimal Amount { get; }
    public Currency Currency { get; }

    public Money(decimal amount, Currency currency)
    {
        var wholeCents = decimal.Round(amount, DecimalPlaces);
        if (wholeCents != amount)
        {
            throw new ArgumentException($"Money must be in whole cents, got {amount}.", nameof(amount));
        }

        // Normalize the scale (1.5m and 1.500m both become 1.50m) so equal amounts compare and print the same.
        Amount = wholeCents + ZeroAtCentScale;
        Currency = currency;
    }

    public static Money Zero(Currency currency) => new(0m, currency);

    public static Money Usd(decimal amount) => new(amount, Currency.USD);

    /// <summary>
    /// Rounds <paramref name="amount"/> to the nearest cent, a half cent away from zero (MidpointRounding.AwayFromZero):
    /// the rounding every pricing step uses.
    /// </summary>
    internal static Money RoundToNearestCent(decimal amount, Currency currency) =>
        new(decimal.Round(amount, DecimalPlaces, MidpointRounding.AwayFromZero), currency);

    /// <summary>
    /// Rounds <paramref name="amount"/> down to the cent. Callers pass non-negative amounts, so ToZero is rounding down.
    /// </summary>
    internal static Money RoundDownToCent(decimal amount, Currency currency) =>
        new(decimal.Round(amount, DecimalPlaces, MidpointRounding.ToZero), currency);

    public static Money operator +(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        var sum = left.Amount + right.Amount;
        return new Money(sum, left.Currency);
    }

    public static Money operator -(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        var difference = left.Amount - right.Amount;
        return new Money(difference, left.Currency);
    }

    public static Money operator *(Money money, int quantity) => new(money.Amount * quantity, money.Currency);

    public override string ToString() => $"{Amount:0.00} {Currency}";

    private static void EnsureSameCurrency(Money left, Money right)
    {
        var isSameCurrency = left.Currency == right.Currency;
        if (!isSameCurrency)
        {
            throw new InvalidOperationException($"Cannot combine {left.Currency} and {right.Currency}.");
        }
    }
}
