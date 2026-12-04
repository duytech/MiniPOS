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
    public async Task Fixed_discount_above_subtotal_is_rejected_and_not_stored()
    {
        var order = await OrderWith(11.50m);

        var result = await _act.ApplyFixedDiscount(order.Id, 11.51m);

        Assert.Equal(ErrorCode.DiscountExceedsSubtotal, result.Error!.Code);
        Assert.Equal("A discount of 11.51 USD is more than the subtotal of 11.50 USD.", result.Error.Message);
        Assert.Null(order.DiscountRate);
        Assert.Null(order.DiscountAmount);
    }

    [Fact]
    public async Task Applying_a_discount_replaces_the_previous_one_and_it_can_be_removed()
    {
        var order = await OrderWith(10.00m);
        await _act.ApplyFixedDiscount(order.Id, 2.00m);

        var replacedResult = await _act.ApplyPercentDiscount(order.Id, 10m);
        var replaced = replacedResult.Data!;
        Assert.Equal(Money.Usd(1.00m), replaced.Discount);
        Assert.Null(order.DiscountAmount);

        var removedResult = await _act.RemoveDiscount(order.Id);
        var removed = removedResult.Data!;
        Assert.Null(order.DiscountRate);
        Assert.Null(order.DiscountAmount);
        Assert.Equal(Money.Usd(10.00m), removed.Total);
    }
}
