using Pos.Application.Orders;
using Pos.Domain.Common;
using Pos.Domain.MenuItems;
using Pos.Domain.Orders;

namespace Pos.Application.Tests;

/// <summary>
/// PayOrderHandler and CancelOrderHandler, plus the open-only rule every changing handler checks: Paid and Cancelled
/// are final.
/// </summary>
public class CloseOrderHandlerTests
{
    private static readonly DateTimeOffset ClosedAt = new(2026, 10, 27, 9, 15, 0, TimeSpan.Zero);
    private static readonly MenuItem Burger = OrderActions.Item("Burger", 12.99m);

    private readonly OrderActions _act = new();

    private static readonly Dictionary<string, Func<OrderActions, Order, Task<Result<OrderDto>>>> Changes = new()
    {
        ["remove-item"] = (act, order) => act.RemoveItem(order.Id, order.Items[0].Id),
        ["change-quantity"] = (act, order) => act.ChangeQuantity(order.Id, order.Items[0].Id, 3),
        ["add-item"] = (act, order) => act.AddItem(order.Id, Burger, 1),
        ["apply-percent-discount"] = (act, order) => act.ApplyPercentDiscount(order.Id, 10m),
        ["apply-fixed-discount"] = (act, order) => act.ApplyFixedDiscount(order.Id, 1.00m),
        ["remove-discount"] = (act, order) => act.RemoveDiscount(order.Id),
        ["set-tip"] = (act, order) => act.SetTip(order.Id, 15m),
        ["remove-tip"] = (act, order) => act.RemoveTip(order.Id),
        ["set-payment-method"] = (act, order) => act.SetPaymentMethod(order.Id, PaymentMethod.Card),
    };

    public static TheoryData<OrderStatus, string> ClosedOrderChanges()
    {
        var data = new TheoryData<OrderStatus, string>();
        foreach (var status in new[] { OrderStatus.Paid, OrderStatus.Cancelled })
        {
            foreach (var change in Changes.Keys)
            {
                data.Add(status, change);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ClosedOrderChanges))]
    public async Task ChangeOrder_ClosedOrder_ReturnsOrderNotOpenAndChangesNothing(
        OrderStatus status, string change)
    {
        var order = _act.NewOrder();
        await _act.AddItem(order.Id, Burger, 1);
        var totalsBefore = OrderPricing.CalculateTotals(order);
        await _act.Close(order.Id, status);
        var savesBefore = _act.Orders.SaveCount;

        var result = await Changes[change](_act, order);

        Assert.Equal(ErrorCode.OrderNotOpen, result.Error!.Code);
        Assert.Equal(OrderErrors.NotOpen(status).Message, result.Error.Message);
        Assert.Equal(1, Assert.Single(order.Items).Quantity);
        Assert.Equal(totalsBefore, OrderPricing.CalculateTotals(order));
        Assert.Equal(PaymentMethod.Cash, order.PaymentMethod);
        Assert.Equal(savesBefore, _act.Orders.SaveCount);
    }

    [Fact]
    public async Task Close_PayOpenOrder_SetsStatusAndPaidAtAndKeepsTotals()
    {
        var order = await AdjustedOrder();
        var totalsBefore = OrderPricing.CalculateTotals(order);

        var totalsResult = await _act.Close(order.Id, OrderStatus.Paid, ClosedAt);
        var totals = totalsResult.Data!;

        Assert.Equal(OrderStatus.Paid, order.Status);
        Assert.Equal(ClosedAt, order.PaidAt);
        Assert.Null(order.CancelledAt);
        Assert.Equal(totalsBefore, OrderPricing.CalculateTotals(order));
        AssertAdjustedOrderTotals(totals);
    }

    [Fact]
    public async Task Close_CancelOpenOrder_SetsStatusAndCancelledAtAndKeepsTotals()
    {
        var order = await AdjustedOrder();
        var totalsBefore = OrderPricing.CalculateTotals(order);

        var totalsResult = await _act.Close(order.Id, OrderStatus.Cancelled, ClosedAt);
        var totals = totalsResult.Data!;

        Assert.Equal(OrderStatus.Cancelled, order.Status);
        Assert.Null(order.PaidAt);
        Assert.Equal(ClosedAt, order.CancelledAt);
        Assert.Equal(totalsBefore, OrderPricing.CalculateTotals(order));
        AssertAdjustedOrderTotals(totals);
    }

    /// <summary>0.70 with a 15% discount, a 15% tip and card, 8.875% tax and a 3% card surcharge.</summary>
    private async Task<Order> AdjustedOrder()
    {
        var order = _act.NewOrder(new Percentage(8.875m), new Percentage(3m));
        await _act.AddPricedItem(order, 0.70m);
        await _act.ApplyPercentDiscount(order.Id, 15m);
        await _act.SetTip(order.Id, 15m);
        await _act.SetPaymentMethod(order.Id, PaymentMethod.Card);
        return order;
    }

    private static void AssertAdjustedOrderTotals(OrderDto totals)
    {
        Assert.Equal(Money.Usd(0.70m), totals.Subtotal);
        Assert.Equal(Money.Usd(0.11m), totals.Discount); // 15% of 0.70 = 0.105, midpoint away from zero
        Assert.Equal(Money.Usd(0.02m), totals.Surcharge); // 3% of 0.59 = 0.0177
        Assert.Equal(Money.Usd(0.05m), totals.Tax); // 8.875% of 0.61 = 0.0541375
        Assert.Equal(Money.Usd(0.09m), totals.Tip); // 15% of 0.59 = 0.0885
        Assert.Equal(Money.Usd(0.75m), totals.Total);
    }

    [Theory]
    [InlineData(OrderStatus.Paid)]
    [InlineData(OrderStatus.Cancelled)]
    public async Task Close_EmptyOrder_ClosesIt(OrderStatus status)
    {
        var order = _act.NewOrder(new Percentage(8.875m));

        var closeResult = await _act.Close(order.Id, status);
        var result = closeResult.Data!;

        Assert.Equal(status, order.Status);
        Assert.Empty(order.Items);
        Assert.Equal(Money.Usd(0.00m), result.Total);
    }

    [Theory]
    [InlineData(OrderStatus.Paid, OrderStatus.Paid)]
    [InlineData(OrderStatus.Paid, OrderStatus.Cancelled)]
    [InlineData(OrderStatus.Cancelled, OrderStatus.Cancelled)]
    [InlineData(OrderStatus.Cancelled, OrderStatus.Paid)]
    public async Task Close_ClosedOrder_ReturnsOrderNotOpen(OrderStatus first, OrderStatus second)
    {
        var order = _act.NewOrder();
        await _act.AddItem(order.Id, Burger, 1);
        await _act.Close(order.Id, first, ClosedAt);
        var (paidAt, cancelledAt) = (order.PaidAt, order.CancelledAt);

        var result = await _act.Close(order.Id, second, ClosedAt.AddMinutes(5));

        Assert.Equal(ErrorCode.OrderNotOpen, result.Error!.Code);
        Assert.Equal(first, order.Status);
        Assert.Equal(paidAt, order.PaidAt);
        Assert.Equal(cancelledAt, order.CancelledAt);
        Assert.Equal(Money.Usd(12.99m), OrderPricing.CalculateTotals(order).Total);
    }

    [Fact]
    public async Task Close_PayWithLocalTime_KeepsPaidAtInUtc()
    {
        var order = _act.NewOrder();
        var closedAt = new DateTimeOffset(2026, 10, 27, 16, 15, 0, TimeSpan.FromHours(7));

        await _act.Close(order.Id, OrderStatus.Paid, closedAt);

        Assert.Equal(closedAt, order.PaidAt);
        Assert.Equal(TimeSpan.Zero, order.PaidAt!.Value.Offset);
    }

    [Fact]
    public async Task Close_CancelWithLocalTime_KeepsCancelledAtInUtc()
    {
        var order = _act.NewOrder();
        var closedAt = new DateTimeOffset(2026, 10, 27, 16, 15, 0, TimeSpan.FromHours(7));

        await _act.Close(order.Id, OrderStatus.Cancelled, closedAt);

        Assert.Equal(closedAt, order.CancelledAt);
        Assert.Equal(TimeSpan.Zero, order.CancelledAt!.Value.Offset);
    }
}
