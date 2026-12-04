using Microsoft.Extensions.Logging;
using Pos.Application.Common;
using Pos.Application.Orders.AddOrderItem;
using Pos.Domain.Common;
using Pos.Domain.MenuItems;

namespace Pos.Application.Tests;

public class AddOrderItemHandlerTests
{
    private static readonly MenuItem Burger = OrderActions.Item("Burger", 12.99m);
    private static readonly MenuItem Fries = OrderActions.Item("Fries", 3.35m);

    private readonly OrderActions _act = new();

    [Fact]
    public async Task Adds_the_item_at_the_menu_price_and_returns_domain_totals()
    {
        var order = _act.NewOrder();

        var pho = OrderActions.Item("Pho", 7.70m);

        var addItemResult = await _act.AddItem(order.Id, pho, 2);
        var result = addItemResult.Data!;

        var item = Assert.Single(result.Items);
        Assert.Equal("Pho", item.Name);
        Assert.Equal(Money.Usd(7.70m), item.UnitPrice);
        Assert.Equal(Money.Usd(15.40m), item.ItemTotal);
        Assert.Equal(Money.Usd(15.40m), result.Subtotal);
        Assert.Equal(Money.Usd(15.40m), result.Total);
        Assert.Equal(1, _act.Orders.SaveCount);
    }

    [Fact]
    public async Task Unknown_order_is_not_found()
    {
        var result = await _act.AddItem(Guid.NewGuid(), Burger, 1);

        Assert.Equal(ErrorCode.OrderNotFound, result.Error!.Code);
        Assert.Equal(0, _act.Orders.SaveCount);
    }

    [Fact]
    public async Task Unknown_menu_item_is_not_found()
    {
        var order = _act.NewOrder();

        var command = new AddOrderItemCommand(order.Id, Guid.NewGuid(), 1, null);

        var result = await new AddOrderItemHandler(_act.Orders, _act.MenuItems, _act.Logger<AddOrderItemHandler>())
            .HandleAsync(command, CancellationToken.None);

        Assert.Equal(ErrorCode.MenuItemNotFound, result.Error!.Code);
        Assert.Equal(0, _act.Orders.SaveCount);
    }

    [Fact]
    public async Task Failed_save_is_logged_and_returned()
    {
        var order = _act.NewOrder();
        var conflict = new ConcurrentChangeException("Changed.", new InvalidOperationException());
        _act.Orders.SaveException = conflict;

        var result = await _act.AddItem(order.Id, Burger, 1);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.ConcurrentChange, result.Error.Code);
        Assert.Equal("Changed.", result.Error.Message);
        var log = Assert.Single(_act.Logs);
        Assert.Equal(LogLevel.Error, log.Level);
        Assert.Same(conflict, log.Exception);
    }

    [Fact]
    public async Task Identical_item_increases_quantity()
    {
        var order = _act.NewOrder();

        await _act.AddItem(order.Id, Burger, 1, "no onions");
        var addItemResult = await _act.AddItem(order.Id, Burger, 2, "no onions");
        var result = addItemResult.Data!;

        Assert.Equal(3, Assert.Single(order.Items).Quantity);
        Assert.Equal(Money.Usd(38.97m), result.Total);
    }

    [Fact]
    public async Task Notes_are_trimmed_and_blank_notes_count_as_no_notes()
    {
        var order = _act.NewOrder();

        await _act.AddItem(order.Id, Burger, 1, null);
        await _act.AddItem(order.Id, Burger, 1, "   ");
        await _act.AddItem(order.Id, Burger, 1, "");
        await _act.AddItem(order.Id, Burger, 1, " no onions ");

        Assert.Equal([3, 1], order.Items.Select(l => l.Quantity));
        Assert.Equal([null, "no onions"], order.Items.Select(l => l.Notes));
    }

    [Fact]
    public async Task Different_notes_create_a_new_item()
    {
        var order = _act.NewOrder();

        await _act.AddItem(order.Id, Burger, 1, "no onions");
        await _act.AddItem(order.Id, Burger, 1, null);

        Assert.Equal(2, order.Items.Count);
    }

    [Fact]
    public async Task Different_menu_item_creates_a_new_item()
    {
        var order = _act.NewOrder();

        await _act.AddItem(order.Id, Burger, 1);
        await _act.AddItem(order.Id, Fries, 1);

        Assert.Equal(2, order.Items.Count);
    }

    [Fact]
    public async Task A_new_menu_price_creates_a_new_item_and_keeps_the_snapshotted_price()
    {
        var order = _act.NewOrder();
        var pho = OrderActions.Item("Pho", 7.70m);
        await _act.AddItem(order.Id, pho, 1);

        pho.Price = Money.Usd(8.00m);
        var addItemResult = await _act.AddItem(order.Id, pho, 1);
        var result = addItemResult.Data!;

        Assert.Equal([Money.Usd(7.70m), Money.Usd(8.00m)], result.Items.Select(l => l.UnitPrice));
        Assert.Equal(Money.Usd(15.70m), result.Total);
    }

    [Fact]
    public async Task Item_quantity_overflow_is_an_error_and_nothing_is_saved()
    {
        var order = _act.NewOrder();
        await _act.AddItem(order.Id, Burger, int.MaxValue);
        var savesBefore = _act.Orders.SaveCount;

        var result = await _act.AddItem(order.Id, Burger, 1);

        Assert.Equal(ErrorCode.ItemQuantityTooLarge, result.Error!.Code);
        Assert.Equal(int.MaxValue, Assert.Single(order.Items).Quantity);
        Assert.Equal(savesBefore, _act.Orders.SaveCount);
    }
}
