using Pos.Domain.Common;
using Pos.Domain.Orders;

namespace Pos.Domain.Tests;

/// <summary>
/// Card surcharge: card surcharge rate × (subtotal − discount), charged only when paying by card, rounded to cents
/// (AwayFromZero). Bases: the surcharge is taxed (tax on subtotal − discount + surcharge) but not tipped
/// (tip on subtotal − discount).
/// </summary>
public class OrderSurchargeTests
{
    private static readonly Percentage NycTax = new(8.875m);
    private static readonly Percentage CardSurcharge = new(3m);

    private static Order OrderWith(decimal subtotal, Percentage taxRate, PaymentMethod paymentMethod)
    {
        var order = TestOrders.New(taxRate, CardSurcharge);
        TestOrders.AddPricedItem(order, subtotal);
        order.PaymentMethod = paymentMethod;
        return order;
    }

    [Fact]
    public void CalculateTotals_CardSurchargeAtMidpoint_RoundsAwayFromZero()
    {
        var order = OrderWith(11.50m, Percentage.Zero, PaymentMethod.Card); // 3% of 11.50 = 0.345

        var totals = OrderPricing.CalculateTotals(order);

        Assert.Equal(Money.Usd(0.35m), totals.Surcharge);
        Assert.Equal(Money.Usd(11.85m), totals.Total);
    }

    [Fact]
    public void CalculateTotals_Cash_HasNoSurcharge()
    {
        var order = OrderWith(11.50m, Percentage.Zero, PaymentMethod.Cash);

        var totals = OrderPricing.CalculateTotals(order);

        Assert.Equal(Money.Usd(0.00m), totals.Surcharge);
        Assert.Equal(Money.Usd(11.50m), totals.Total);
    }

    [Fact]
    public void CalculateTotals_DiscountedCardOrder_SurchargesSubtotalAfterDiscount()
    {
        var order = OrderWith(12.00m, Percentage.Zero, PaymentMethod.Card);
        order.DiscountAmount = Money.Usd(2.00m);

        var totals = OrderPricing.CalculateTotals(order);

        Assert.Equal(Money.Usd(0.30m), totals.Surcharge); // 3% of 10.00; on the subtotal it would be 0.36
        Assert.Equal(Money.Usd(10.30m), totals.Total);
    }

    [Fact]
    public void CalculateTotals_CardOrderWithTax_TaxesTheSurcharge()
    {
        var order = OrderWith(10.00m, NycTax, PaymentMethod.Card);

        var totals = OrderPricing.CalculateTotals(order);

        Assert.Equal(Money.Usd(0.30m), totals.Surcharge);
        Assert.Equal(Money.Usd(0.91m), totals.Tax); // 8.875% of 10.30 = 0.914125; of 10.00 it would be 0.89
        Assert.Equal(Money.Usd(11.21m), totals.Total);
    }

    [Fact]
    public void CalculateTotals_CardOrderWithTip_DoesNotTipTheSurcharge()
    {
        var order = OrderWith(10.00m, Percentage.Zero, PaymentMethod.Card);
        order.TipRate = new Percentage(18m);

        var totals = OrderPricing.CalculateTotals(order);

        Assert.Equal(Money.Usd(1.80m), totals.Tip); // 18% of 10.00; of 10.30 it would be 1.85
        Assert.Equal(Money.Usd(12.10m), totals.Total);
    }

    [Fact]
    public void CalculateTotals_CardOrderWithAllAdjustments_RoundsEachStepBeforeTheNext()
    {
        var order = OrderWith(5.00m, NycTax, PaymentMethod.Card);
        order.DiscountRate = new Percentage(15m);
        order.TipRate = new Percentage(18m);

        var totals = OrderPricing.CalculateTotals(order);

        Assert.Equal(Money.Usd(0.75m), totals.Discount);
        Assert.Equal(Money.Usd(0.13m), totals.Surcharge); // 3% of 4.25 = 0.1275
        Assert.Equal(Money.Usd(0.39m), totals.Tax); // 8.875% of 4.38 = 0.388725
        Assert.Equal(Money.Usd(0.77m), totals.Tip); // 18% of 4.25 = 0.765
        // Rounding only at the end: 4.25 + 0.1275 + 0.388503125 + 0.765 = 5.531003125, i.e. 5.53.
        Assert.Equal(Money.Usd(5.54m), totals.Total);
    }
}
