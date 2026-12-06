using Pos.Domain.Common;
using Pos.Domain.Orders;

namespace Pos.Domain.Tests;

/// <summary>
/// Even split: the order is priced first, then its subtotal, discount, surcharge, tax and tip are each divided by the
/// number of parts, rounded down to the cent, and the leftover cents of each amount go to the first part.
/// Every amount of the parts must add up exactly to the order's amount.
/// </summary>
public class OrderSplitEvenTests
{
    private static readonly Percentage NycTax = new(8.875m);
    private static readonly Percentage CardSurcharge = new(3m);

    private static Order OrderWithItems(Percentage taxRate, params decimal[] prices) =>
        TestOrders.WithItems(taxRate, CardSurcharge, prices).Order;

    private static Money[] Usd(params decimal[] amounts) => amounts.Select(Money.Usd).ToArray();

    [Fact]
    public void SplitEvenly_LeftoverCent_GoesToFirstPart()
    {
        var order = OrderWithItems(Percentage.Zero, 100.00m);

        var parts = OrderSplitting.SplitEvenly(order, 3).Data!;

        // 100.00 / 3 = 33.333… → 33.33 each, leftover 0.01 to the first part.
        Assert.Equal(Usd(33.34m, 33.33m, 33.33m), parts.Select(p => p.Subtotal));
        Assert.Equal(Usd(33.34m, 33.33m, 33.33m), parts.Select(p => p.Total));
        Assert.All(parts, p => Assert.Empty(p.ItemIds));
    }

    [Fact]
    public void SplitEvenly_MorePartsThanCents_LeavesZeroParts()
    {
        var order = OrderWithItems(Percentage.Zero, 0.05m);

        var parts = OrderSplitting.SplitEvenly(order, 10).Data!;

        Assert.Equal([Money.Usd(0.05m), .. Enumerable.Repeat(Money.Usd(0.00m), 9)], parts.Select(p => p.Total));
    }

    [Fact]
    public void SplitEvenly_ShareOnHalfCent_RoundsDownWithNoNegativePart()
    {
        var order = OrderWithItems(NycTax, 0.24m); // tax 8.875% of 0.24 = 0.0213 → 0.02

        var parts = OrderSplitting.SplitEvenly(order, 4).Data!;

        // 0.02 / 4 = 0.005 → 0.00 each, leftover 0.02 to the first part. Rounding half up would give 0.01 each and
        // leave the first part −0.01.
        Assert.Equal(Usd(0.02m, 0.00m, 0.00m, 0.00m), parts.Select(p => p.Tax));
        Assert.Equal(Usd(0.08m, 0.06m, 0.06m, 0.06m), parts.Select(p => p.Total));
        AssertNoNegativeAmounts(parts);
    }

    [Fact]
    public void SplitEvenly_OnePart_ReturnsWholeOrder()
    {
        var order = OrderWithItems(NycTax, 3.33m, 3.33m, 3.33m);
        order.TipRate = new Percentage(18m);
        var totals = OrderPricing.CalculateTotals(order);

        var parts = OrderSplitting.SplitEvenly(order, 1).Data!;

        var part = Assert.Single(parts);
        Assert.Equal(
            (totals.Subtotal, totals.Discount, totals.Surcharge, totals.Tax, totals.Tip, totals.Total),
            (part.Subtotal, part.Discount, part.Surcharge, part.Tax, part.Tip, part.Total));
    }

    [Fact]
    public void SplitEvenly_AllAdjustments_DividesEachSeparately()
    {
        var order = OrderWithItems(NycTax, 3.33m, 3.33m, 3.33m);
        order.DiscountRate = new Percentage(15m);
        order.PaymentMethod = PaymentMethod.Card;
        order.TipRate = new Percentage(18m);
        // Order: subtotal 9.99, discount 1.50, surcharge 0.25, tax 0.78, tip 1.53, total 11.05.

        var parts = OrderSplitting.SplitEvenly(order, 4).Data!;

        Assert.Equal(Usd(2.52m, 2.49m, 2.49m, 2.49m), parts.Select(p => p.Subtotal)); // 9.99 / 4 = 2.4975
        Assert.Equal(Usd(0.39m, 0.37m, 0.37m, 0.37m), parts.Select(p => p.Discount)); // 1.50 / 4 = 0.375
        Assert.Equal(Usd(0.07m, 0.06m, 0.06m, 0.06m), parts.Select(p => p.Surcharge)); // 0.25 / 4 = 0.0625
        Assert.Equal(Usd(0.21m, 0.19m, 0.19m, 0.19m), parts.Select(p => p.Tax)); // 0.78 / 4 = 0.195: rounds down, not up
        Assert.Equal(Usd(0.39m, 0.38m, 0.38m, 0.38m), parts.Select(p => p.Tip)); // 1.53 / 4 = 0.3825
        Assert.Equal(Usd(2.80m, 2.75m, 2.75m, 2.75m), parts.Select(p => p.Total));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(11)]
    public void SplitEvenly_AnyPartCount_PartsAddUpToOrder(int partCount)
    {
        var order = OrderWithItems(NycTax, 12.99m, 7.45m, 0.99m, 23.10m);
        order.DiscountRate = new Percentage(12.5m);
        order.PaymentMethod = PaymentMethod.Card;
        order.TipRate = new Percentage(20m);
        var totals = OrderPricing.CalculateTotals(order);

        var parts = OrderSplitting.SplitEvenly(order, partCount).Data!;

        Assert.Equal(partCount, parts.Count);
        Assert.Equal(totals.Subtotal, Sum(parts.Select(p => p.Subtotal)));
        Assert.Equal(totals.Discount, Sum(parts.Select(p => p.Discount)));
        Assert.Equal(totals.Surcharge, Sum(parts.Select(p => p.Surcharge)));
        Assert.Equal(totals.Tax, Sum(parts.Select(p => p.Tax)));
        Assert.Equal(totals.Tip, Sum(parts.Select(p => p.Tip)));
        Assert.Equal(totals.Total, Sum(parts.Select(p => p.Total)));
        Assert.All(parts, p => Assert.Equal(p.Subtotal - p.Discount + p.Surcharge + p.Tax + p.Tip, p.Total));
        Assert.All(parts.Skip(1), p => Assert.Equal(parts[^1].Total, p.Total));
        // Shares are rounded down, so the first part takes between 0 and N − 1 extra cents of each amount.
        Assert.All(parts.Skip(1), p =>
        {
            AssertLeftover(parts[0].Subtotal, p.Subtotal, partCount);
            AssertLeftover(parts[0].Discount, p.Discount, partCount);
            AssertLeftover(parts[0].Surcharge, p.Surcharge, partCount);
            AssertLeftover(parts[0].Tax, p.Tax, partCount);
            AssertLeftover(parts[0].Tip, p.Tip, partCount);
        });
        AssertNoNegativeAmounts(parts);
    }

    private static void AssertNoNegativeAmounts(IEnumerable<SplitPart> parts) =>
        Assert.All(parts, p => Assert.All(
            [p.Subtotal, p.Discount, p.Surcharge, p.Tax, p.Tip, p.Total],
            amount => Assert.True(amount.Amount >= 0m, $"Negative part amount {amount.Amount}.")));

    private static void AssertLeftover(Money first, Money other, int partCount)
    {
        var leftover = first - other;
        Assert.InRange(leftover.Amount, 0m, (partCount - 1) * 0.01m);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void SplitEvenly_FewerThanOnePart_ReturnsInvalidSplit(int partCount)
    {
        var order = OrderWithItems(NycTax, 10.00m);

        var error = OrderSplitting.SplitEvenly(order, partCount).Error!;

        Assert.Equal(ErrorCode.InvalidSplit, error.Code);
    }

    private static Money Sum(IEnumerable<Money> amounts) =>
        amounts.Aggregate(Money.Zero(Currency.USD), (sum, amount) => sum + amount);
}
