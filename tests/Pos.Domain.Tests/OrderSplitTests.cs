using Pos.Domain.Common;
using Pos.Domain.Orders;

namespace Pos.Domain.Tests;

/// <summary>
/// Split by item: each part gets whole items; the order's discount, surcharge, tax and tip are each shared by the
/// part's share of the subtotal, rounded down to the cent, with the leftover cents going to the part with the largest
/// subtotal (the earlier part on a tie). Every amount of the parts must add up exactly to the order's amount.
/// </summary>
public class OrderSplitTests
{
    private static readonly Percentage NycTax = new(8.875m);
    private static readonly Percentage CardSurcharge = new(3m);
    private const string TwoPartsNeededMessage = "A split needs at least two parts.";

    private static (Order Order, Guid[] ItemIds) OrderWithItems(Percentage taxRate, params decimal[] prices) =>
        TestOrders.WithItems(taxRate, CardSurcharge, prices);

    private static Guid[] Part(params Guid[] itemIds) => itemIds;

    [Fact]
    public void Split_TiedSubtotals_LeftoverCentsGoToEarlierPart()
    {
        var (order, l) = OrderWithItems(NycTax, 3.33m, 3.33m, 3.33m); // tax 8.875% of 9.99 = 0.8866 → 0.89

        var parts = OrderSplitting.Split(order, [Part(l[0]), Part(l[1]), Part(l[2])]).Data!;

        // 0.89 / 3 = 0.2966 → 0.29 each, leftover 0.02.
        Assert.Equal([Money.Usd(0.31m), Money.Usd(0.29m), Money.Usd(0.29m)], parts.Select(p => p.Tax));
        Assert.Equal([Money.Usd(3.64m), Money.Usd(3.62m), Money.Usd(3.62m)], parts.Select(p => p.Total));
    }

    [Fact]
    public void Split_DifferentSubtotals_LeftoverCentGoesToLargestPart()
    {
        var (order, l) = OrderWithItems(NycTax, 1.00m, 2.33m); // tax 8.875% of 3.33 = 0.2955 → 0.30

        var parts = OrderSplitting.Split(order, [Part(l[0]), Part(l[1])]).Data!;

        // 0.30 × 1.00/3.33 = 0.0900 → 0.09; 0.30 × 2.33/3.33 = 0.2099 → 0.20; leftover 0.01 to the 2.33 part.
        Assert.Equal([Money.Usd(0.09m), Money.Usd(0.21m)], parts.Select(p => p.Tax));
        Assert.Equal([Money.Usd(1.09m), Money.Usd(2.54m)], parts.Select(p => p.Total));
    }

    [Fact]
    public void Split_ShareOnHalfCent_RoundsDownWithNoNegativePart()
    {
        var (order, l) = OrderWithItems(NycTax, 0.06m, 0.06m, 0.06m, 0.06m); // tax 8.875% of 0.24 = 0.0213 → 0.02

        var parts = OrderSplitting.Split(order, [Part(l[0]), Part(l[1]), Part(l[2]), Part(l[3])]).Data!;

        // 0.02 / 4 = 0.005 → 0.00 each, leftover 0.02 to the first part (tie). Rounding half up would give 0.01 each
        // and a leftover of −0.01: taxes [−0.01, 0.01, 0.01, 0.01].
        Assert.Equal([Money.Usd(0.02m), Money.Usd(0.00m), Money.Usd(0.00m), Money.Usd(0.00m)], parts.Select(p => p.Tax));
        Assert.Equal([Money.Usd(0.08m), Money.Usd(0.06m), Money.Usd(0.06m), Money.Usd(0.06m)], parts.Select(p => p.Total));
        AssertNoNegativeAmounts(parts);
    }

    [Fact]
    public void Split_HalfCentShareOfRoundedUpTax_RoundsDown()
    {
        var (order, l) = OrderWithItems(NycTax, 0.05m, 0.05m, 0.05m, 0.05m); // tax 8.875% of 0.20 = 0.01775 → 0.02

        var parts = OrderSplitting.Split(order, [Part(l[0]), Part(l[1]), Part(l[2]), Part(l[3])]).Data!;

        // 0.02 / 4 = 0.005 → 0.00 each, leftover 0.02 to the first part; half up would leave the first part −0.01.
        Assert.Equal([Money.Usd(0.02m), Money.Usd(0.00m), Money.Usd(0.00m), Money.Usd(0.00m)], parts.Select(p => p.Tax));
        Assert.Equal([Money.Usd(0.07m), Money.Usd(0.05m), Money.Usd(0.05m), Money.Usd(0.05m)], parts.Select(p => p.Total));
        AssertNoNegativeAmounts(parts);
    }

    [Fact]
    public void Split_AllAdjustments_SharesEachSeparately()
    {
        var (order, l) = OrderWithItems(NycTax, 3.33m, 3.33m, 3.33m);
        order.DiscountRate = new Percentage(15m);
        order.PaymentMethod = PaymentMethod.Card;
        order.TipRate = new Percentage(18m);
        // Order: subtotal 9.99, discount 1.50, surcharge 0.25, tax 0.78, tip 1.53, total 11.05.

        var parts = OrderSplitting.Split(order, [Part(l[0]), Part(l[1]), Part(l[2])]).Data!;

        Assert.All(parts, p => Assert.Equal(Money.Usd(0.50m), p.Discount));
        Assert.Equal([Money.Usd(0.09m), Money.Usd(0.08m), Money.Usd(0.08m)], parts.Select(p => p.Surcharge));
        Assert.All(parts, p => Assert.Equal(Money.Usd(0.26m), p.Tax));
        Assert.All(parts, p => Assert.Equal(Money.Usd(0.51m), p.Tip));
        Assert.Equal([Money.Usd(3.69m), Money.Usd(3.68m), Money.Usd(3.68m)], parts.Select(p => p.Total));
        Assert.Equal(Money.Usd(11.05m), OrderPricing.CalculateTotals(order).Total);
    }

    /// <summary>
    /// Every combination of no discount, a 15% discount or a fixed 1.00 discount; cash or card (surcharge); no tip or
    /// an 18% tip.
    /// </summary>
    public static TheoryData<Percentage?, Money?, PaymentMethod, Percentage?> PricingCombinations()
    {
        var data = new TheoryData<Percentage?, Money?, PaymentMethod, Percentage?>();
        (Percentage? Rate, Money? Amount)[] discounts = [(null, null), (new Percentage(15m), null), (null, Money.Usd(1.00m))];
        foreach (var (discountRate, discountAmount) in discounts)
        {
            foreach (var paymentMethod in new[] { PaymentMethod.Cash, PaymentMethod.Card })
            {
                foreach (var tipRate in new Percentage?[] { null, new Percentage(18m) })
                {
                    data.Add(discountRate, discountAmount, paymentMethod, tipRate);
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(PricingCombinations))]
    public void Split_AnyPricingCombination_PartsAddUpToOrder(
        Percentage? discountRate, Money? discountAmount, PaymentMethod paymentMethod, Percentage? tipRate)
    {
        var (order, l) = OrderWithItems(NycTax, 3.33m, 4.17m, 2.51m, 15.40m, 0.99m);
        order.DiscountRate = discountRate;
        order.DiscountAmount = discountAmount;
        order.PaymentMethod = paymentMethod;
        order.TipRate = tipRate;
        Guid[][] itemIdsPerPart = [Part(l[0], l[2]), Part(l[1]), Part(l[3], l[4])];
        var totals = OrderPricing.CalculateTotals(order);

        var parts = OrderSplitting.Split(order, itemIdsPerPart).Data!;

        Money Sum(Func<SplitPart, Money> amount) => parts.Aggregate(Money.Usd(0m), (sum, p) => sum + amount(p));
        Assert.Equal(totals.Subtotal, Sum(p => p.Subtotal));
        Assert.Equal(totals.Discount, Sum(p => p.Discount));
        Assert.Equal(totals.Surcharge, Sum(p => p.Surcharge));
        Assert.Equal(totals.Tax, Sum(p => p.Tax));
        Assert.Equal(totals.Tip, Sum(p => p.Tip));
        Assert.Equal(totals.Total, Sum(p => p.Total));
        AssertNoNegativeAmounts(parts);
    }

    private static void AssertNoNegativeAmounts(IEnumerable<SplitPart> parts) =>
        Assert.All(parts, p => Assert.All(
            [p.Subtotal, p.Discount, p.Surcharge, p.Tax, p.Tip, p.Total],
            amount => Assert.True(amount.Amount >= 0m, $"Negative part amount {amount.Amount}.")));

    [Fact]
    public void Split_OnePart_ReturnsTwoPartsNeededError()
    {
        var (order, l) = OrderWithItems(NycTax, 3.33m, 4.17m);
        Guid[][] itemIdsPerPart = [Part(l[0], l[1])];

        var error = OrderSplitting.Split(order, itemIdsPerPart).Error!;

        Assert.Equal(TwoPartsNeededMessage, error.Message);
    }

    [Fact]
    public void Split_ItemMissingFromParts_ReturnsEveryItemNeededError()
    {
        var (order, l) = OrderWithItems(NycTax, 3.33m, 4.17m, 2.51m);

        var error = OrderSplitting.Split(order, [Part(l[0]), Part(l[1])]).Error!;

        Assert.Equal("Every item of the order must be in a part of the split.", error.Message);
    }

    [Fact]
    public void Split_ItemInTwoParts_ReturnsInvalidSplit()
    {
        var (order, l) = OrderWithItems(NycTax, 3.33m, 4.17m);
        Guid[][] itemIdsPerPart = [Part(l[0], l[1]), Part(l[1])];

        var error = OrderSplitting.Split(order, itemIdsPerPart).Error!;

        Assert.Equal(ErrorCode.InvalidSplit, error.Code);
    }

    [Fact]
    public void Split_ItemFromAnotherOrder_ReturnsItemNotOnOrder()
    {
        var (order, l) = OrderWithItems(NycTax, 3.33m);

        var error = OrderSplitting.Split(order, [Part(l[0]), Part(Guid.NewGuid())]).Error!;

        Assert.Equal(ErrorCode.ItemNotOnOrder, error.Code);
    }

    [Fact]
    public void Split_EmptyPart_ReturnsInvalidSplit()
    {
        var (order, l) = OrderWithItems(NycTax, 3.33m);

        var error = OrderSplitting.Split(order, [Part(l[0]), Part()]).Error!;

        Assert.Equal(ErrorCode.InvalidSplit, error.Code);
    }

    [Fact]
    public void Split_NoParts_ReturnsTwoPartsNeededError()
    {
        var (order, _) = OrderWithItems(NycTax, 3.33m);

        var error = OrderSplitting.Split(order, []).Error!;

        Assert.Equal(TwoPartsNeededMessage, error.Message);
    }
}
