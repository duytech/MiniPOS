using Pos.Domain.Common;
using Pos.Domain.Orders;

namespace Pos.Application.Tests;

public class ChangeOrderMenuItemQuantityHandlerTests
{
    private readonly OrderActions _act = new();

    [Fact]
    public async Task ChangeQuantity_HigherQuantity_ReplacesItAndKeepsOtherItems()
    {
        var order = _act.NewOrder();
        var burger = await _act.AddPricedItem(order, 12.99m, 2);
        var fries = await _act.AddPricedItem(order, 3.35m);

        var raisedResult = await _act.ChangeQuantity(order.Id, burger, 5);
        var raised = raisedResult.Data!;

        Assert.Equal([5, 1], order.Items.Select(l => l.Quantity));
        Assert.Equal([burger, fries], order.Items.Select(l => l.Id));
        Assert.Equal(Money.Usd(68.30m), raised.Total); // 12.99 × 5 + 3.35
    }

    [Fact]
    public async Task ChangeQuantity_LowerQuantity_ReplacesItAndKeepsOtherItems()
    {
        var order = _act.NewOrder();
        var burger = await _act.AddPricedItem(order, 12.99m, 2);
        var fries = await _act.AddPricedItem(order, 3.35m);

        var loweredResult = await _act.ChangeQuantity(order.Id, burger, 1);
        var lowered = loweredResult.Data!;

        Assert.Equal([1, 1], order.Items.Select(l => l.Quantity));
        Assert.Equal([burger, fries], order.Items.Select(l => l.Id));
        Assert.Equal(Money.Usd(16.34m), lowered.Total); // 12.99 + 3.35
    }

    [Fact]
    public async Task ChangeQuantity_SameQuantity_LeavesOrderUnchanged()
    {
        var order = _act.NewOrder();
        var burger = await _act.AddPricedItem(order, 12.99m, 2);

        var changeQuantityResult = await _act.ChangeQuantity(order.Id, burger, 2);
        var result = changeQuantityResult.Data!;

        Assert.Equal(2, Assert.Single(order.Items).Quantity);
        Assert.Equal(Money.Usd(25.98m), result.Total);
    }

    [Fact]
    public async Task ChangeQuantity_UnknownItem_ReturnsNotFoundAndSavesNothing()
    {
        var order = _act.NewOrder();
        await _act.AddPricedItem(order, 12.99m);
        var savesBefore = _act.Orders.SaveCount;

        var result = await _act.ChangeQuantity(order.Id, Guid.NewGuid(), 3);

        Assert.Equal(ErrorCode.OrderItemNotFound, result.Error!.Code);
        Assert.Equal(1, Assert.Single(order.Items).Quantity);
        Assert.Equal(savesBefore, _act.Orders.SaveCount);
    }

    [Fact]
    public async Task ChangeQuantity_PercentDiscountAndTip_FollowNewSubtotalAndRoundAwayFromZero()
    {
        var order = _act.NewOrder();
        var tea = await _act.AddPricedItem(order, 0.35m, 4);
        var discountedResult = await _act.ApplyPercentDiscount(order.Id, 15m);
        var discounted = discountedResult.Data!;
        await _act.SetTip(order.Id, 10m);

        var totalsResult = await _act.ChangeQuantity(order.Id, tea, 2);
        var totals = totalsResult.Data!;

        Assert.Equal(Money.Usd(0.21m), discounted.Discount); // before the change: 15% of 1.40
        Assert.Equal(Money.Usd(0.70m), totals.Subtotal);
        Assert.Equal(Money.Usd(0.11m), totals.Discount); // 15% of 0.70 = 0.105
        Assert.Equal(Money.Usd(0.06m), totals.Tip); // 10% of tip base 0.59 = 0.059
        Assert.Equal(Money.Usd(0.65m), totals.Total);
    }

    [Fact]
    public async Task ChangeQuantity_FixedDiscountEqualToNewSubtotal_AllowsLowering()
    {
        var order = _act.NewOrder();
        var pho = await _act.AddPricedItem(order, 3.85m, 3);
        await _act.ApplyFixedDiscount(order.Id, 7.70m);

        var totalsResult = await _act.ChangeQuantity(order.Id, pho, 2);
        var totals = totalsResult.Data!;

        Assert.Equal(Money.Usd(7.70m), totals.Subtotal);
        Assert.Equal(Money.Usd(7.70m), totals.Discount);
        Assert.Equal(Money.Usd(0.00m), totals.Total);
    }

    [Fact]
    public async Task ChangeQuantity_FixedDiscountAboveNewSubtotal_RejectsLowering()
    {
        var order = _act.NewOrder();
        var pho = await _act.AddPricedItem(order, 3.85m, 3);
        await _act.ApplyFixedDiscount(order.Id, 7.71m);

        var result = await _act.ChangeQuantity(order.Id, pho, 2);

        Assert.Equal(ErrorCode.DiscountExceedsSubtotal, result.Error!.Code);
        Assert.StartsWith("A quantity of 2 would leave a subtotal of 7.70 USD", result.Error.Message);
        Assert.Equal(3, order.Items[0].Quantity);
        Assert.Equal(Money.Usd(3.84m), OrderPricing.CalculateTotals(order).Total); // 11.55 − 7.71
    }

    [Fact]
    public async Task ChangeQuantity_FixedDiscountAndHigherQuantity_AllowsRaising()
    {
        var order = _act.NewOrder();
        var pho = await _act.AddPricedItem(order, 3.85m, 2);
        await _act.ApplyFixedDiscount(order.Id, 7.70m);

        var totalsResult = await _act.ChangeQuantity(order.Id, pho, 3);
        var totals = totalsResult.Data!;

        Assert.Equal(Money.Usd(3.85m), totals.Total); // 11.55 − 7.70
    }
}
