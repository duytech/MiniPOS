using Pos.Domain.Common;
using Pos.Domain.Orders;

namespace Pos.Application.Tests;

public class RemoveOrderMenuItemHandlerTests
{
    private readonly OrderActions _act = new();

    [Fact]
    public async Task RemoveItem_OneOfTwoItems_KeepsTheOtherItem()
    {
        var order = _act.NewOrder();
        var burger = await _act.AddPricedItem(order, 12.99m, 2);
        var fries = await _act.AddPricedItem(order, 3.35m);

        var removeItemResult = await _act.RemoveItem(order.Id, burger);
        var result = removeItemResult.Data!;

        Assert.Equal(fries, Assert.Single(order.Items).Id);
        Assert.Equal(Money.Usd(3.35m), result.Total);
    }

    [Fact]
    public async Task RemoveItem_LastItem_LeavesOrderOpenAndEmpty()
    {
        var order = _act.NewOrder();
        var burger = await _act.AddPricedItem(order, 12.99m);

        var removeItemResult = await _act.RemoveItem(order.Id, burger);
        var result = removeItemResult.Data!;

        Assert.Empty(order.Items);
        Assert.Equal(OrderStatus.Open, order.Status);
        Assert.Equal(Money.Usd(0.00m), result.Total);
    }

    [Fact]
    public async Task RemoveItem_UnknownItem_ReturnsNotFoundAndSavesNothing()
    {
        var order = _act.NewOrder();
        await _act.AddPricedItem(order, 12.99m);
        var savesBefore = _act.Orders.SaveCount;

        var result = await _act.RemoveItem(order.Id, Guid.NewGuid());

        Assert.Equal(ErrorCode.OrderItemNotFound, result.Error!.Code);
        Assert.Single(order.Items);
        Assert.Equal(savesBefore, _act.Orders.SaveCount);
    }

    [Fact]
    public async Task RemoveItem_PercentDiscount_FollowsNewSubtotalAndRoundsAwayFromZero()
    {
        var order = _act.NewOrder();
        await _act.AddPricedItem(order, 0.70m);
        var tea = await _act.AddPricedItem(order, 2.00m);
        var discountedResult = await _act.ApplyPercentDiscount(order.Id, 15m);
        var discounted = discountedResult.Data!;

        var totalsResult = await _act.RemoveItem(order.Id, tea);
        var totals = totalsResult.Data!;

        Assert.Equal(Money.Usd(0.41m), discounted.Discount); // before the removal: 15% of 2.70 = 0.405
        Assert.Equal(Money.Usd(0.70m), totals.Subtotal);
        Assert.Equal(Money.Usd(0.11m), totals.Discount); // 15% of 0.70 = 0.105
        Assert.Equal(Money.Usd(0.59m), totals.Total);
    }

    [Fact]
    public async Task RemoveItem_FixedDiscountEqualToNewSubtotal_AllowsRemoving()
    {
        var order = _act.NewOrder();
        await _act.AddPricedItem(order, 7.70m);
        var tea = await _act.AddPricedItem(order, 2.00m);
        await _act.ApplyFixedDiscount(order.Id, 7.70m);

        var totalsResult = await _act.RemoveItem(order.Id, tea);
        var totals = totalsResult.Data!;

        Assert.Equal(Money.Usd(7.70m), totals.Discount);
        Assert.Equal(Money.Usd(0.00m), totals.Total);
    }

    [Fact]
    public async Task RemoveItem_FixedDiscountAboveNewSubtotal_RejectsRemoving()
    {
        var order = _act.NewOrder();
        await _act.AddPricedItem(order, 7.70m);
        var tea = await _act.AddPricedItem(order, 2.00m);
        await _act.ApplyFixedDiscount(order.Id, 7.71m);

        var result = await _act.RemoveItem(order.Id, tea);

        Assert.Equal(ErrorCode.DiscountExceedsSubtotal, result.Error!.Code);
        Assert.Equal(
            "Removing the item would leave a subtotal of 7.70 USD, less than the discount of 7.71 USD. " +
            "Change or remove the discount first.",
            result.Error.Message);
        Assert.Equal(2, order.Items.Count);
        Assert.Equal(Money.Usd(1.99m), OrderPricing.CalculateTotals(order).Total);
    }
}
