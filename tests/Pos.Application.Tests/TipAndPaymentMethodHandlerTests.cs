using Pos.Domain.Common;
using Pos.Domain.Orders;

namespace Pos.Application.Tests;

/// <summary>SetTipHandler, RemoveTipHandler and SetPaymentMethodHandler.</summary>
public class TipAndPaymentMethodHandlerTests
{
    private readonly OrderActions _act = new();

    [Fact]
    public async Task RemoveTip_TippedOrder_SetsTipToZero()
    {
        var order = _act.NewOrder();
        await _act.AddPricedItem(order, 12.00m);
        var tippedResult = await _act.SetTip(order.Id, 18m);
        var tipped = tippedResult.Data!;

        var removeTipResult = await _act.RemoveTip(order.Id);
        var result = removeTipResult.Data!;

        Assert.Equal(Money.Usd(2.16m), tipped.Tip);
        Assert.Null(order.TipRate);
        Assert.Equal(Money.Usd(0.00m), result.Tip);
    }

    [Fact]
    public async Task SetPaymentMethod_CashAfterCard_RemovesSurcharge()
    {
        var order = _act.NewOrder(cardSurchargeRate: new Percentage(3m));
        await _act.AddPricedItem(order, 11.50m);
        var cardResult = await _act.SetPaymentMethod(order.Id, PaymentMethod.Card);
        var card = cardResult.Data!;

        var cashResult = await _act.SetPaymentMethod(order.Id, PaymentMethod.Cash);
        var cash = cashResult.Data!;

        Assert.Equal(Money.Usd(0.35m), card.Surcharge);
        Assert.Equal(PaymentMethod.Cash, order.PaymentMethod);
        Assert.Equal(Money.Usd(0.00m), cash.Surcharge);
    }
}
