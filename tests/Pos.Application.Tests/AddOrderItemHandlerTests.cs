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

    private const string Notes = "no onions";
    private const string ConflictMessage = "Changed.";

    private readonly OrderActions _act = new();

    [Fact]
    public async Task AddItem_NewItem_AddsAtMenuPriceAndReturnsTotals()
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
    public async Task AddItem_UnknownOrder_ReturnsOrderNotFound()
    {
        var result = await _act.AddItem(Guid.NewGuid(), Burger, 1);

        Assert.Equal(ErrorCode.OrderNotFound, result.Error!.Code);
        Assert.Equal(0, _act.Orders.SaveCount);
    }

    [Fact]
    public async Task AddItem_UnknownMenuItem_ReturnsMenuItemNotFound()
    {
        var order = _act.NewOrder();
        var command = new AddOrderItemCommand(order.Id, Guid.NewGuid(), 1, null);

        var result = await new AddOrderItemHandler(_act.Orders, _act.MenuItems, _act.Logger<AddOrderItemHandler>())
            .HandleAsync(command, CancellationToken.None);

        Assert.Equal(ErrorCode.MenuItemNotFound, result.Error!.Code);
        Assert.Equal(0, _act.Orders.SaveCount);
    }

    [Fact]
    public async Task AddItem_SaveFails_LogsAndReturnsTheError()
    {
        var order = _act.NewOrder();
        var conflict = new ConcurrentChangeException(ConflictMessage, new InvalidOperationException());
        _act.Orders.SaveException = conflict;

        var result = await _act.AddItem(order.Id, Burger, 1);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.ConcurrentChange, result.Error.Code);
        Assert.Equal(ConflictMessage, result.Error.Message);
        var log = Assert.Single(_act.Logs);
        Assert.Equal(LogLevel.Error, log.Level);
        Assert.Same(conflict, log.Exception);
    }

    [Fact]
    public async Task AddItem_IdenticalItem_IncreasesQuantity()
    {
        var order = _act.NewOrder();
        await _act.AddItem(order.Id, Burger, 1, Notes);

        var addItemResult = await _act.AddItem(order.Id, Burger, 2, Notes);
        var result = addItemResult.Data!;

        Assert.Equal(3, Assert.Single(order.Items).Quantity);
        Assert.Equal(Money.Usd(38.97m), result.Total);
    }

    [Theory]
    [InlineData("   ")]
    [InlineData("")]
    public async Task AddItem_BlankNotes_CountsAsNoNotes(string notes)
    {
        var order = _act.NewOrder();
        await _act.AddItem(order.Id, Burger, 1, null);

        await _act.AddItem(order.Id, Burger, 1, notes);

        var item = Assert.Single(order.Items);
        Assert.Equal(2, item.Quantity);
        Assert.Null(item.Notes);
    }

    [Fact]
    public async Task AddItem_NotesWithSpaces_TrimsNotes()
    {
        var order = _act.NewOrder();
        await _act.AddItem(order.Id, Burger, 1, Notes);

        await _act.AddItem(order.Id, Burger, 1, $" {Notes} ");

        var item = Assert.Single(order.Items);
        Assert.Equal(2, item.Quantity);
        Assert.Equal(Notes, item.Notes);
    }

    [Fact]
    public async Task AddItem_DifferentNotes_CreatesNewItem()
    {
        var order = _act.NewOrder();
        await _act.AddItem(order.Id, Burger, 1, Notes);

        await _act.AddItem(order.Id, Burger, 1, null);

        Assert.Equal(2, order.Items.Count);
    }

    [Fact]
    public async Task AddItem_DifferentMenuItem_CreatesNewItem()
    {
        var order = _act.NewOrder();
        await _act.AddItem(order.Id, Burger, 1);

        await _act.AddItem(order.Id, Fries, 1);

        Assert.Equal(2, order.Items.Count);
    }

    [Fact]
    public async Task AddItem_NewMenuPrice_CreatesNewItemAndKeepsOldPrice()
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
    public async Task AddItem_QuantityOverflow_ReturnsErrorAndSavesNothing()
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
