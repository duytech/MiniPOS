using System.Globalization;
using Pos.Domain.Common;

namespace Pos.Domain.Tests;

public class MoneyTests
{
    [Theory]
    [InlineData("10.005")]
    [InlineData("0.125")]
    [InlineData("1.001")]
    public void Usd_AmountNotWholeCents_Throws(string amount)
    {
        Assert.Throws<ArgumentException>(() => Money.Usd(decimal.Parse(amount, CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData("15.4")]
    [InlineData("15.400")]
    public void Usd_AmountWithOtherScale_NormalizesToTwoDecimals(string amount)
    {
        var value = decimal.Parse(amount, CultureInfo.InvariantCulture);

        var money = Money.Usd(value);

        Assert.Equal("15.40", money.Amount.ToString(CultureInfo.InvariantCulture));
        Assert.Equal(Money.Usd(15.40m), money);
    }

    [Fact]
    public void Add_TwoAmounts_ReturnsExactCents()
    {
        var sum = Money.Usd(0.10m) + Money.Usd(0.20m);

        Assert.Equal(Money.Usd(0.30m), sum);
    }

    [Fact]
    public void Subtract_TwoAmounts_ReturnsExactCents()
    {
        var difference = Money.Usd(0.30m) - Money.Usd(0.20m);

        Assert.Equal(Money.Usd(0.10m), difference);
    }

    [Theory]
    [InlineData("1.15", "3.45")]
    [InlineData("0.67", "2.01")]
    public void Multiply_ByQuantity_ReturnsExactCents(string unitPrice, string expected)
    {
        var price = Money.Usd(decimal.Parse(unitPrice, CultureInfo.InvariantCulture));

        var total = price * 3;

        Assert.Equal(Money.Usd(decimal.Parse(expected, CultureInfo.InvariantCulture)), total);
    }
}
