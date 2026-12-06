using Pos.Domain.Common;
using Pos.Domain.Orders;

namespace Pos.Application.Tests;

/// <summary>Applying and removing the order discount (ApplyDiscountHandler, RemoveDiscountHandler).</summary>
public class ApplyDiscountHandlerTests
{
    private readonly OrderActions _act = new();

    private async Task<Order> OrderWith(decimal subtotal)
    {
        var order = _act.NewOrder();
        await _act.AddPricedItem(order, subtotal);
        return order;
    }

    [Fact]
    public async Task ApplyFixedDiscount_AboveSubtotal_ReturnsErrorAndStoresNothing()
    {
        var order = await OrderWith(11.50m);

        var result = await _act.ApplyFixedDiscount(order.Id, 11.51m);

        Assert.Equal(ErrorCode.DiscountExceedsSubtotal, result.Error!.Code);
        Assert.Equal("A discount of 11.51 USD is more than the subtotal of 11.50 USD.", result.Error.Message);
        Assert.Null(order.DiscountRate);
        Assert.Null(order.DiscountAmount);
    }

    [Fact]
    public async Task ApplyPercentDiscount_ExistingFixedDiscount_ReplacesIt()
    {
        var order = await OrderWith(10.00m);
        await _act.ApplyFixedDiscount(order.Id, 2.00m);

        var replacedResult = await _act.ApplyPercentDiscount(order.Id, 10m);
        var replaced = replacedResult.Data!;

        Assert.Equal(Money.Usd(1.00m), replaced.Discount);
        Assert.Null(order.DiscountAmount);
    }

    [Fact]
    public async Task RemoveDiscount_ExistingDiscount_RemovesIt()
    {
        var order = await OrderWith(10.00m);
        await _act.ApplyPercentDiscount(order.Id, 10m);

        var removedResult = await _act.RemoveDiscount(order.Id);
        var removed = removedResult.Data!;

        Assert.Null(order.DiscountRate);
        Assert.Null(order.DiscountAmount);
        Assert.Equal(Money.Usd(10.00m), removed.Total);
    }
}
