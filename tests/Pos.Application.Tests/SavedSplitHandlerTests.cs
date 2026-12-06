using Pos.Application.Orders;
using Pos.Domain.Common;
using Pos.Domain.Orders;

namespace Pos.Application.Tests;

/// <summary>
/// The saved split by item (SaveSplit, GetSplit, PreviewSplit, RemoveSplit handlers): only the item → part assignment
/// is stored; its amounts are recomputed on every read. Save, preview and remove need an open order; reading works in
/// any status. Only a real change of the order clears it; a no-op, a rejected change, pay and cancel keep it.
/// </summary>
public class SavedSplitHandlerTests
{
    private static readonly Percentage NycTax = new(8.875m);
    private static readonly Percentage CardSurcharge = new(3m);

    private readonly OrderActions _act = new();

    private async Task<(Order Order, Guid[] ItemIds)> OrderWithItems(params decimal[] prices)
    {
        var order = _act.NewOrder(NycTax, CardSurcharge);
        var itemIds = new List<Guid>();
        foreach (var price in prices)
        {
            var itemId = await _act.AddPricedItem(order, price);
            itemIds.Add(itemId);
        }

        return (order, itemIds.ToArray());
    }

    private static Guid[] Part(params Guid[] itemIds) => itemIds;

    /// <summary>An order with two items and a saved split of one item per part.</summary>
    private async Task<(Order Order, Guid[] ItemIds)> OrderWithSavedSplit()
    {
        var (order, l) = await OrderWithItems(60.00m, 40.00m);
        await _act.SaveSplit(order.Id, Part(l[0]), Part(l[1]));
        return (order, l);
    }

    /// <summary>An order with a 10% discount, a 15% tip and cash, and a saved split.</summary>
    private async Task<(Order Order, Guid[] ItemIds)> OrderWithAdjustmentsAndSavedSplit()
    {
        var (order, l) = await OrderWithItems(60.00m, 40.00m);
        await _act.ApplyPercentDiscount(order.Id, 10m);
        await _act.SetTip(order.Id, 15m);
        await _act.SetPaymentMethod(order.Id, PaymentMethod.Cash);
        await _act.SaveSplit(order.Id, Part(l[0]), Part(l[1]));
        return (order, l);
    }

    private async Task<IEnumerable<IReadOnlyList<Guid>>> SavedItemIds(Guid orderId)
    {
        var splitResult = await _act.GetSplit(orderId);
        return splitResult.Data!.Parts.Select(p => p.ItemIds);
    }

    [Fact]
    public async Task SaveSplit_TwoParts_ReturnsSplitWithExactCents()
    {
        var (order, l) = await OrderWithItems(60.00m, 40.00m);

        var savedResult = await _act.SaveSplit(order.Id, Part(l[0]), Part(l[1]));
        var saved = savedResult.Data!;

        Assert.Equal(Money.Usd(8.88m), OrderPricing.CalculateTotals(order).Tax);
        AssertSixtyFortySplit(saved, l);
    }

    [Fact]
    public async Task GetSplit_SavedSplit_ReturnsItWithExactCents()
    {
        var (order, l) = await OrderWithSavedSplit();

        var readResult = await _act.GetSplit(order.Id);
        var read = readResult.Data!;

        AssertSixtyFortySplit(read, l);
    }

    /// <summary>
    /// Order tax 8.875% of 100.00 = 8.875 → 8.88 (midpoint, away from zero).
    /// Shares: 8.88 × 60/100 = 5.328 → 5.32, 8.88 × 40/100 = 3.552 → 3.55; leftover 0.01 to the 60.00 part.
    /// </summary>
    private static void AssertSixtyFortySplit(OrderSplitDto split, Guid[] l)
    {
        Assert.Equal([Money.Usd(60.00m), Money.Usd(40.00m)], split.Parts.Select(p => p.Subtotal));
        Assert.Equal([Money.Usd(5.33m), Money.Usd(3.55m)], split.Parts.Select(p => p.Tax));
        Assert.Equal([Money.Usd(65.33m), Money.Usd(43.55m)], split.Parts.Select(p => p.Total));
        Assert.Equal([[l[0]], [l[1]]], split.Parts.Select(p => p.ItemIds));
    }

    [Fact]
    public async Task GetSplit_AllAdjustments_SharesEachSeparately()
    {
        var (order, l) = await OrderWithItems(6.00m, 4.00m);
        await _act.ApplyPercentDiscount(order.Id, 15m);
        await _act.SetPaymentMethod(order.Id, PaymentMethod.Card);
        await _act.SetTip(order.Id, 18m);
        await _act.SaveSplit(order.Id, Part(l[0]), Part(l[1]));
        var totals = OrderPricing.CalculateTotals(order);

        var partsResult = await _act.GetSplit(order.Id);
        var parts = partsResult.Data!.Parts;

        // Order: subtotal 10.00, discount 1.50, surcharge 3% of 8.50 = 0.255 → 0.26, tax 8.875% of 8.76 = 0.77745 → 0.78,
        // tip 18% of 8.50 = 1.53, total 11.07.
        Assert.Equal(
            [Money.Usd(10.00m), Money.Usd(1.50m), Money.Usd(0.26m), Money.Usd(0.78m), Money.Usd(1.53m), Money.Usd(11.07m)],
            [totals.Subtotal, totals.Discount, totals.Surcharge, totals.Tax, totals.Tip, totals.Total]);
        Assert.Equal([Money.Usd(0.90m), Money.Usd(0.60m)], parts.Select(p => p.Discount));
        Assert.Equal([Money.Usd(0.16m), Money.Usd(0.10m)], parts.Select(p => p.Surcharge)); // 0.156 → 0.15 + 0.01, 0.104 → 0.10
        Assert.Equal([Money.Usd(0.47m), Money.Usd(0.31m)], parts.Select(p => p.Tax)); // 0.468 → 0.46 + 0.01, 0.312 → 0.31
        Assert.Equal([Money.Usd(0.92m), Money.Usd(0.61m)], parts.Select(p => p.Tip)); // 0.918 → 0.91 + 0.01, 0.612 → 0.61
        Assert.Equal([Money.Usd(6.65m), Money.Usd(4.42m)], parts.Select(p => p.Total));
    }

    [Fact]
    public async Task PreviewSplit_TwoParts_PricesSplitWithoutSaving()
    {
        var (order, l) = await OrderWithItems(60.00m, 40.00m);

        var partsResult = await _act.PreviewSplit(order.Id, Part(l[0]), Part(l[1]));
        var parts = partsResult.Data!.Parts;

        Assert.Equal([Money.Usd(65.33m), Money.Usd(43.55m)], parts.Select(p => p.Total));
        Assert.Empty(order.SavedSplitParts);
    }

    [Fact]
    public async Task GetSplit_NoSavedSplit_ReturnsSplitNotFound()
    {
        var (order, _) = await OrderWithItems(60.00m, 40.00m);

        var getResult = await _act.GetSplit(order.Id);

        Assert.Equal(ErrorCode.SplitNotFound, getResult.Error!.Code);
    }

    [Fact]
    public async Task RemoveSplit_NoSavedSplit_ReturnsSplitNotFound()
    {
        var (order, _) = await OrderWithItems(60.00m, 40.00m);

        var removeResult = await _act.RemoveSplit(order.Id);

        Assert.Equal(ErrorCode.SplitNotFound, removeResult.Error!.Code);
    }

    [Fact]
    public async Task SaveSplit_SavedSplit_ReplacesIt()
    {
        var (order, l) = await OrderWithItems(1.00m, 2.00m, 3.00m);
        var secondAndThird = Part(l[1], l[2]);
        await _act.SaveSplit(order.Id, Part(l[0]), secondAndThird);

        await _act.SaveSplit(order.Id, Part(l[2]), Part(l[0]), Part(l[1]));

        var partsResult = await _act.GetSplit(order.Id);
        var parts = partsResult.Data!.Parts;
        Assert.Equal([[l[2]], [l[0]], [l[1]]], parts.Select(p => p.ItemIds));
        Assert.Equal([Money.Usd(3.00m), Money.Usd(1.00m), Money.Usd(2.00m)], parts.Select(p => p.Subtotal));
        Assert.Equal([0, 1, 2], order.SavedSplitParts.Select(p => p.Position).Order());
    }

    [Fact]
    public async Task SaveSplit_InvalidSplit_ReturnsErrorAndKeepsSavedSplit()
    {
        var (order, l) = await OrderWithSavedSplit();
        var onePart = Part(l[0], l[1]);

        var saveResult = await _act.SaveSplit(order.Id, onePart);

        Assert.Equal(ErrorCode.InvalidSplit, saveResult.Error!.Code);
        var savedItemIds = await SavedItemIds(order.Id);
        Assert.Equal([[l[0]], [l[1]]], savedItemIds);
    }

    [Fact]
    public async Task RemoveSplit_SavedSplit_ClearsIt()
    {
        var (order, _) = await OrderWithSavedSplit();

        var removeResult = await _act.RemoveSplit(order.Id);

        Assert.True(removeResult.Data!);
        Assert.Empty(order.SavedSplitParts);
    }

    [Theory]
    [InlineData(OrderStatus.Paid)]
    [InlineData(OrderStatus.Cancelled)]
    public async Task GetSplit_ClosedOrder_ReturnsSavedSplit(OrderStatus status)
    {
        var (order, _) = await OrderWithSavedSplit();
        await _act.Close(order.Id, status);

        var splitResult = await _act.GetSplit(order.Id);

        Assert.Equal([Money.Usd(65.33m), Money.Usd(43.55m)], splitResult.Data!.Parts.Select(p => p.Total));
    }

    [Theory]
    [InlineData(OrderStatus.Paid)]
    [InlineData(OrderStatus.Cancelled)]
    public async Task SaveSplit_ClosedOrder_ReturnsOrderNotOpen(OrderStatus status)
    {
        var (order, l) = await OrderWithSavedSplit();
        await _act.Close(order.Id, status);

        var saveResult = await _act.SaveSplit(order.Id, Part(l[1]), Part(l[0]));

        Assert.Equal(OrderErrors.NotOpen(status).Message, saveResult.Error!.Message);
        var savedItemIds = await SavedItemIds(order.Id);
        Assert.Equal([[l[0]], [l[1]]], savedItemIds);
    }

    [Theory]
    [InlineData(OrderStatus.Paid)]
    [InlineData(OrderStatus.Cancelled)]
    public async Task PreviewSplit_ClosedOrder_ReturnsOrderNotOpen(OrderStatus status)
    {
        var (order, l) = await OrderWithSavedSplit();
        await _act.Close(order.Id, status);

        var previewResult = await _act.PreviewSplit(order.Id, Part(l[1]), Part(l[0]));

        Assert.Equal(OrderErrors.NotOpen(status).Message, previewResult.Error!.Message);
    }

    [Theory]
    [InlineData(OrderStatus.Paid)]
    [InlineData(OrderStatus.Cancelled)]
    public async Task RemoveSplit_ClosedOrder_ReturnsOrderNotOpen(OrderStatus status)
    {
        var (order, l) = await OrderWithSavedSplit();
        await _act.Close(order.Id, status);

        var removeResult = await _act.RemoveSplit(order.Id);

        Assert.Equal(OrderErrors.NotOpen(status).Message, removeResult.Error!.Message);
        var savedItemIds = await SavedItemIds(order.Id);
        Assert.Equal([[l[0]], [l[1]]], savedItemIds);
    }

    /// <summary>Real changes of an order made by <see cref="OrderWithAdjustmentsAndSavedSplit"/>.</summary>
    private static readonly Dictionary<string, Func<OrderActions, Guid, Guid[], Task<Result<OrderDto>>>> RealChangeActions = new()
    {
        ["add-item"] = (act, orderId, _) => act.AddItem(orderId, OrderActions.Item("Tea", 2.00m), 1),
        ["remove-item"] = (act, orderId, l) => act.RemoveItem(orderId, l[1]),
        ["change-quantity"] = (act, orderId, l) => act.ChangeQuantity(orderId, l[0], 2),
        ["apply-other-discount"] = (act, orderId, _) => act.ApplyPercentDiscount(orderId, 20m),
        ["remove-discount"] = (act, orderId, _) => act.RemoveDiscount(orderId),
        ["set-other-tip"] = (act, orderId, _) => act.SetTip(orderId, 18m),
        ["remove-tip"] = (act, orderId, _) => act.RemoveTip(orderId),
        ["set-other-payment-method"] = (act, orderId, _) => act.SetPaymentMethod(orderId, PaymentMethod.Card),
    };

    /// <summary>Changes to the value <see cref="OrderWithAdjustmentsAndSavedSplit"/> already has.</summary>
    private static readonly Dictionary<string, Func<OrderActions, Guid, Guid[], Task<Result<OrderDto>>>> SameValueActions = new()
    {
        ["same-quantity"] = (act, orderId, l) => act.ChangeQuantity(orderId, l[0], 1),
        ["same-discount"] = (act, orderId, _) => act.ApplyPercentDiscount(orderId, 10.0m),
        ["same-tip"] = (act, orderId, _) => act.SetTip(orderId, 15m),
        ["same-payment-method"] = (act, orderId, _) => act.SetPaymentMethod(orderId, PaymentMethod.Cash),
    };

    /// <summary>Removing an adjustment that <see cref="OrderWithSavedSplit"/> does not have.</summary>
    private static readonly Dictionary<string, Func<OrderActions, Guid, Task<Result<OrderDto>>>> RemoveMissingActions = new()
    {
        ["remove-missing-discount"] = (act, orderId) => act.RemoveDiscount(orderId),
        ["remove-missing-tip"] = (act, orderId) => act.RemoveTip(orderId),
    };

    public static TheoryData<string> RealChanges => [.. RealChangeActions.Keys];

    [Theory]
    [MemberData(nameof(RealChanges))]
    public async Task ChangeOrder_RealChange_ClearsSavedSplit(string change)
    {
        var (order, l) = await OrderWithAdjustmentsAndSavedSplit();

        var result = await RealChangeActions[change](_act, order.Id, l);

        Assert.True(result.IsSuccess);
        Assert.Empty(order.SavedSplitParts);
    }

    [Fact]
    public async Task AddItem_MoreOfExistingItem_ClearsSavedSplit()
    {
        var order = _act.NewOrder(NycTax, CardSurcharge);
        var pho = OrderActions.Item("Pho", 9.50m);
        await _act.AddItem(order.Id, pho, 1);
        var tea = await _act.AddPricedItem(order, 2.00m);
        await _act.SaveSplit(order.Id, Part(order.Items[0].Id), Part(tea));

        await _act.AddItem(order.Id, pho, 1);

        Assert.Equal(2, order.Items.Count);
        Assert.Empty(order.SavedSplitParts);
    }

    public static TheoryData<string> SameValueChanges => [.. SameValueActions.Keys];

    [Theory]
    [MemberData(nameof(SameValueChanges))]
    public async Task ChangeOrder_SameValue_KeepsSavedSplit(string change)
    {
        var (order, l) = await OrderWithAdjustmentsAndSavedSplit();

        var result = await SameValueActions[change](_act, order.Id, l);

        Assert.True(result.IsSuccess);
        var savedItemIds = await SavedItemIds(order.Id);
        Assert.Equal([[l[0]], [l[1]]], savedItemIds);
    }

    public static TheoryData<string> RemovingMissingAdjustments => [.. RemoveMissingActions.Keys];

    [Theory]
    [MemberData(nameof(RemovingMissingAdjustments))]
    public async Task ChangeOrder_RemoveMissingAdjustment_KeepsSavedSplit(string change)
    {
        var (order, l) = await OrderWithSavedSplit();

        var result = await RemoveMissingActions[change](_act, order.Id);

        Assert.True(result.IsSuccess);
        var savedItemIds = await SavedItemIds(order.Id);
        Assert.Equal([[l[0]], [l[1]]], savedItemIds);
    }

    [Fact]
    public async Task ApplyFixedDiscount_SameAmount_KeepsSavedSplit()
    {
        var (order, l) = await OrderWithItems(60.00m, 40.00m);
        await _act.ApplyFixedDiscount(order.Id, 5.00m);
        await _act.SaveSplit(order.Id, Part(l[0]), Part(l[1]));

        await _act.ApplyFixedDiscount(order.Id, 5.00m);

        Assert.NotEmpty(order.SavedSplitParts);
    }

    [Fact]
    public async Task ApplyFixedDiscount_DifferentAmount_ClearsSavedSplit()
    {
        var (order, l) = await OrderWithItems(60.00m, 40.00m);
        await _act.ApplyFixedDiscount(order.Id, 5.00m);
        await _act.SaveSplit(order.Id, Part(l[0]), Part(l[1]));

        await _act.ApplyFixedDiscount(order.Id, 5.01m);

        Assert.Empty(order.SavedSplitParts);
    }

    [Fact]
    public async Task ApplyFixedDiscount_PercentDiscountOfSameValue_ClearsSavedSplit()
    {
        var (order, l) = await OrderWithItems(60.00m, 40.00m);
        await _act.ApplyPercentDiscount(order.Id, 5m);
        await _act.SaveSplit(order.Id, Part(l[0]), Part(l[1]));

        await _act.ApplyFixedDiscount(order.Id, 5.00m);

        Assert.Empty(order.SavedSplitParts);
    }

    [Fact]
    public async Task RemoveItem_RejectedChange_KeepsSavedSplit()
    {
        var (order, l) = await OrderWithItems(60.00m, 40.00m);
        await _act.ApplyFixedDiscount(order.Id, 50.00m);
        await _act.SaveSplit(order.Id, Part(l[0]), Part(l[1]));

        var removeItemResult = await _act.RemoveItem(order.Id, l[0]);

        Assert.Equal(ErrorCode.DiscountExceedsSubtotal, removeItemResult.Error!.Code);
        Assert.NotEmpty(order.SavedSplitParts);
    }
}
