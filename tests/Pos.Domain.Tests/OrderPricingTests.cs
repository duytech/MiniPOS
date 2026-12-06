using System.Globalization;
using Pos.Domain.Common;
using Pos.Domain.Orders;

namespace Pos.Domain.Tests;

/// <summary>
/// Order pricing: subtotal → discount → tax → tip, each rounded to cents (AwayFromZero) before the next step.
/// Bases: tax on (subtotal − discount); tip on (subtotal − discount), i.e. pre-tax.
/// Midpoint cases use amounts whose cent digit is even, so ToEven would round the other way.
/// </summary>
public class OrderPricingTests
{
    private static readonly Percentage NycTax = new(8.875m);

    private static Order OrderWith(decimal subtotal, Percentage taxRate)
    {
        var order = TestOrders.New(taxRate);
        TestOrders.AddPricedItem(order, subtotal);
        return order;
    }

    [Fact]
    public void CalculateTotals_NewOrder_ReturnsZeroTotals()
    {
        var order = TestOrders.New();

        var totals = OrderPricing.CalculateTotals(order);

        Assert.Equal(Money.Usd(0.00m), totals.Subtotal);
        Assert.Equal(Money.Usd(0.00m), totals.Total);
    }

    [Fact]
    public void CalculateItemTotal_UnitPriceAndQuantity_ReturnsPriceTimesQuantity()
    {
        var item = TestOrders.AddPricedItem(TestOrders.New(), 3.35m, 3);

        var itemTotal = OrderPricing.CalculateItemTotal(item);

        Assert.Equal(Money.Usd(10.05m), itemTotal);
    }

    [Fact]
    public void CalculateTotals_SeveralItems_SubtotalIsSumOfItemTotals()
    {
        var order = TestOrders.New();
        TestOrders.AddPricedItem(order, 12.99m, 2); // 25.98
        TestOrders.AddPricedItem(order, 3.35m, 3); // 10.05

        var totals = OrderPricing.CalculateTotals(order);

        Assert.Equal(Money.Usd(36.03m), totals.Subtotal);
        Assert.Equal(Money.Usd(36.03m), totals.Total);
    }

    [Fact]
    public void CalculateTotals_TenAndTwentyCents_ReturnsThirtyCentsWithoutDrift()
    {
        var order = TestOrders.New();
        TestOrders.AddPricedItem(order, 0.10m);
        TestOrders.AddPricedItem(order, 0.20m);

        var totals = OrderPricing.CalculateTotals(order);

        Assert.Equal(Money.Usd(0.30m), totals.Total);
    }

    [Theory]
    [InlineData(0, "10.03")]
    [InlineData(1, "23.02")]
    [InlineData(5, "74.98")] // 64.95 + 10.03
    public void CalculateSubtotalWithQuantity_NewQuantity_ReplacesOnlyThatItem(int quantity, string expected)
    {
        var order = TestOrders.New();
        var burger = TestOrders.AddPricedItem(order, 12.99m, 2); // 25.98
        TestOrders.AddPricedItem(order, 10.03m);

        var subtotal = OrderPricing.CalculateSubtotalWithQuantity(order, burger, quantity);

        Assert.Equal(Money.Usd(decimal.Parse(expected, CultureInfo.InvariantCulture)), subtotal);
    }

    [Fact]
    public void CalculateSubtotalWithQuantity_AnyQuantity_LeavesOrderUnchanged()
    {
        var order = TestOrders.New();
        var burger = TestOrders.AddPricedItem(order, 12.99m, 2); // 25.98
        TestOrders.AddPricedItem(order, 10.03m);

        OrderPricing.CalculateSubtotalWithQuantity(order, burger, 5);

        Assert.Equal(2, burger.Quantity);
        Assert.Equal(Money.Usd(36.01m), OrderPricing.CalculateSubtotal(order));
    }

    [Fact]
    public void CalculateTotals_PercentDiscountAtMidpoint_RoundsAwayFromZero()
    {
        var order = OrderWith(11.50m, Percentage.Zero);
        order.DiscountRate = new Percentage(15m); // 1.725

        var totals = OrderPricing.CalculateTotals(order);

        Assert.Equal(Money.Usd(1.73m), totals.Discount);
        Assert.Equal(Money.Usd(9.77m), totals.Total);
    }

    [Fact]
    public void CalculateTotals_FixedDiscount_SubtractsExactly()
    {
        var order = OrderWith(11.50m, Percentage.Zero);
        order.DiscountAmount = Money.Usd(2.00m);

        var totals = OrderPricing.CalculateTotals(order);

        Assert.Equal(Money.Usd(2.00m), totals.Discount);
        Assert.Equal(Money.Usd(9.50m), totals.Total);
    }

    [Fact]
    public void CalculateTotals_DiscountEqualToSubtotal_LeavesNothingToTaxOrTip()
    {
        var order = OrderWith(11.50m, NycTax);
        order.TipRate = new Percentage(18m);
        order.DiscountAmount = Money.Usd(11.50m);

        var totals = OrderPricing.CalculateTotals(order);

        Assert.Equal(Money.Usd(0.00m), totals.Tax);
        Assert.Equal(Money.Usd(0.00m), totals.Tip);
        Assert.Equal(Money.Usd(0.00m), totals.Total);
    }

    [Fact]
    public void CalculateTotals_Tax_RoundsToCents()
    {
        var order = OrderWith(10.00m, NycTax);

        var totals = OrderPricing.CalculateTotals(order); // 0.8875

        Assert.Equal(Money.Usd(0.89m), totals.Tax);
        Assert.Equal(Money.Usd(10.89m), totals.Total);
    }

    [Fact]
    public void CalculateTotals_TaxAtMidpoint_RoundsAwayFromZero()
    {
        var order = OrderWith(12.00m, NycTax);

        var totals = OrderPricing.CalculateTotals(order); // 1.065

        Assert.Equal(Money.Usd(1.07m), totals.Tax);
        Assert.Equal(Money.Usd(13.07m), totals.Total);
    }

    [Fact]
    public void CalculateTotals_DiscountedOrder_TaxesSubtotalAfterDiscount()
    {
        var order = OrderWith(12.00m, NycTax);
        order.DiscountAmount = Money.Usd(2.00m); // tax base 10.00 → 0.8875

        var totals = OrderPricing.CalculateTotals(order);

        Assert.Equal(Money.Usd(0.89m), totals.Tax);
        Assert.Equal(Money.Usd(10.89m), totals.Total);
    }

    [Fact]
    public void CalculateTotals_TipAtMidpoint_RoundsAwayFromZero()
    {
        var order = OrderWith(12.30m, Percentage.Zero);
        order.TipRate = new Percentage(15m); // 1.845

        var totals = OrderPricing.CalculateTotals(order);

        Assert.Equal(Money.Usd(1.85m), totals.Tip);
        Assert.Equal(Money.Usd(14.15m), totals.Total);
    }

    [Fact]
    public void CalculateTotals_TaxedOrder_TipsPreTaxAmount()
    {
        var order = OrderWith(12.00m, NycTax);
        order.TipRate = new Percentage(18m);

        var totals = OrderPricing.CalculateTotals(order);

        Assert.Equal(Money.Usd(2.16m), totals.Tip); // 18% of 12.00; of 13.07 it would be 2.35
        Assert.Equal(Money.Usd(15.23m), totals.Total); // 12.00 + 1.07 + 2.16
    }

    [Fact]
    public void CalculateTotals_DiscountedOrder_TipsSubtotalAfterDiscount()
    {
        var order = OrderWith(12.00m, Percentage.Zero);
        order.TipRate = new Percentage(18m);
        order.DiscountAmount = Money.Usd(2.00m); // tip base 10.00

        var totals = OrderPricing.CalculateTotals(order);

        Assert.Equal(Money.Usd(1.80m), totals.Tip);
    }

    [Fact]
    public void CalculateTotals_AllAdjustments_RoundsEachStepBeforeTheNext()
    {
        var order = OrderWith(5.00m, NycTax);
        order.DiscountRate = new Percentage(15m);
        order.TipRate = new Percentage(18m);

        var totals = OrderPricing.CalculateTotals(order);

        // discount 0.75 → base 4.25; tax 0.3771875 → 0.38; tip 0.765 → 0.77.
        // Rounding only the final total would give 5.39 (4.25 + 0.3771875 + 0.765 = 5.3921875).
        Assert.Equal(Money.Usd(5.00m), totals.Subtotal);
        Assert.Equal(Money.Usd(0.75m), totals.Discount);
        Assert.Equal(Money.Usd(0.38m), totals.Tax);
        Assert.Equal(Money.Usd(0.77m), totals.Tip);
        Assert.Equal(Money.Usd(5.40m), totals.Total);
    }
}
