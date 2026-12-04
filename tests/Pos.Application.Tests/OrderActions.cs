using Microsoft.Extensions.Logging;
using Pos.Application.Orders;
using Pos.Application.Orders.AddOrderItem;
using Pos.Application.Orders.ApplyDiscount;
using Pos.Application.Orders.CancelOrder;
using Pos.Application.Orders.ChangeOrderMenuItemQuantity;
using Pos.Application.Orders.GetSplit;
using Pos.Application.Orders.PayOrder;
using Pos.Application.Orders.PreviewSplit;
using Pos.Application.Orders.RemoveDiscount;
using Pos.Application.Orders.RemoveOrderMenuItem;
using Pos.Application.Orders.RemoveSplit;
using Pos.Application.Orders.RemoveTip;
using Pos.Application.Orders.SaveSplit;
using Pos.Application.Orders.SetPaymentMethod;
using Pos.Application.Orders.SetTip;
using Pos.Domain.Common;
using Pos.Domain.MenuItems;
using Pos.Domain.Orders;

namespace Pos.Application.Tests;

/// <summary>Runs the real order handlers against in-memory fakes, one call per use case.</summary>
internal sealed class OrderActions
{
    public FakeOrderRepository Orders { get; } = new();
    public FakeMenuItemRepository MenuItems { get; } = new();
    public FixedTimeProvider Time { get; } = new();

    /// <summary>What the handlers logged, in order.</summary>
    public List<(LogLevel Level, Exception? Exception)> Logs { get; } = [];

    public ILogger<T> Logger<T>() => new RecordingLogger<T>(Logs);

    /// <summary>An open, empty order in the repository, paid in cash.</summary>
    public Order NewOrder(Percentage? taxRate = null, Percentage? cardSurchargeRate = null)
    {
        var order = new Order
        {
            Id = Guid.NewGuid(),
            Status = OrderStatus.Open,
            CreatedAt = DateTimeOffset.UtcNow,
            Currency = Currency.USD,
            TaxRate = taxRate ?? Percentage.Zero,
            CardSurchargeRate = cardSurchargeRate ?? Percentage.Zero,
            PaymentMethod = PaymentMethod.Cash,
        };
        Orders.Add(order);
        return order;
    }

    public static MenuItem Item(string name, decimal price) =>
        new() { Id = Guid.NewGuid(), Name = name, Price = Money.Usd(price) };

    public Task<Result<OrderDto>> AddItem(Guid orderId, MenuItem menuItem, int quantity, string? notes = null)
    {
        MenuItems.MenuItems.TryAdd(menuItem.Id, menuItem);
        var command = new AddOrderItemCommand(orderId, menuItem.Id, quantity, notes);
        return new AddOrderItemHandler(Orders, MenuItems, Logger<AddOrderItemHandler>())
            .HandleAsync(command, CancellationToken.None);
    }

    /// <summary>Adds a new item of a new menu item and returns its id.</summary>
    public async Task<Guid> AddPricedItem(Order order, decimal price, int quantity = 1)
    {
        var menuItem = Item($"Item {order.Items.Count}", price);
        var added = await AddItem(order.Id, menuItem, quantity);
        return added.Data!.Items[^1].Id;
    }

    public Task<Result<OrderDto>> RemoveItem(Guid orderId, Guid itemId)
    {
        var command = new RemoveOrderMenuItemCommand(orderId, itemId);
        return new RemoveOrderMenuItemHandler(Orders, Logger<RemoveOrderMenuItemHandler>())
            .HandleAsync(command, CancellationToken.None);
    }

    public Task<Result<OrderDto>> ChangeQuantity(Guid orderId, Guid itemId, int quantity)
    {
        var command = new ChangeOrderMenuItemQuantityCommand(orderId, itemId, quantity);
        return new ChangeOrderMenuItemQuantityHandler(Orders, Logger<ChangeOrderMenuItemQuantityHandler>())
            .HandleAsync(command, CancellationToken.None);
    }

    public Task<Result<OrderDto>> ApplyPercentDiscount(Guid orderId, decimal percent)
    {
        var command = new ApplyDiscountCommand(orderId, new Percentage(percent), null);
        return new ApplyDiscountHandler(Orders, Logger<ApplyDiscountHandler>())
            .HandleAsync(command, CancellationToken.None);
    }

    public Task<Result<OrderDto>> ApplyFixedDiscount(Guid orderId, decimal amount)
    {
        var command = new ApplyDiscountCommand(orderId, null, Money.Usd(amount));
        return new ApplyDiscountHandler(Orders, Logger<ApplyDiscountHandler>())
            .HandleAsync(command, CancellationToken.None);
    }

    public Task<Result<OrderDto>> RemoveDiscount(Guid orderId) =>
        new RemoveDiscountHandler(Orders, Logger<RemoveDiscountHandler>()).HandleAsync(new RemoveDiscountCommand(orderId), CancellationToken.None);

    public Task<Result<OrderDto>> SetTip(Guid orderId, decimal percent)
    {
        var command = new SetTipCommand(orderId, new Percentage(percent));
        return new SetTipHandler(Orders, Logger<SetTipHandler>())
            .HandleAsync(command, CancellationToken.None);
    }

    public Task<Result<OrderDto>> RemoveTip(Guid orderId) =>
        new RemoveTipHandler(Orders, Logger<RemoveTipHandler>()).HandleAsync(new RemoveTipCommand(orderId), CancellationToken.None);

    public Task<Result<OrderDto>> SetPaymentMethod(Guid orderId, PaymentMethod paymentMethod)
    {
        var command = new SetPaymentMethodCommand(orderId, paymentMethod);
        return new SetPaymentMethodHandler(Orders, Logger<SetPaymentMethodHandler>())
            .HandleAsync(command, CancellationToken.None);
    }

    /// <summary>Pays or cancels the order at <paramref name="at"/> (the fake clock's time when null).</summary>
    public Task<Result<OrderDto>> Close(Guid orderId, OrderStatus status, DateTimeOffset? at = null)
    {
        if (at is { } time)
        {
            Time.Now = time;
        }

        return status switch
        {
            OrderStatus.Paid => new PayOrderHandler(Orders, Time, Logger<PayOrderHandler>())
                .HandleAsync(new PayOrderCommand(orderId), CancellationToken.None),
            OrderStatus.Cancelled => new CancelOrderHandler(Orders, Time, Logger<CancelOrderHandler>())
                .HandleAsync(new CancelOrderCommand(orderId), CancellationToken.None),
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Paid or Cancelled"),
        };
    }

    public Task<Result<OrderSplitDto>> PreviewSplit(Guid orderId, params Guid[][] parts)
    {
        var query = new PreviewSplitQuery(orderId, parts);
        return new PreviewSplitHandler(Orders).HandleAsync(query, CancellationToken.None);
    }

    public Task<Result<OrderSplitDto>> SaveSplit(Guid orderId, params Guid[][] parts)
    {
        var command = new SaveSplitCommand(orderId, parts);
        return new SaveSplitHandler(Orders, Logger<SaveSplitHandler>()).HandleAsync(command, CancellationToken.None);
    }

    public Task<Result<bool?>> RemoveSplit(Guid orderId) =>
        new RemoveSplitHandler(Orders, Logger<RemoveSplitHandler>()).HandleAsync(new RemoveSplitCommand(orderId), CancellationToken.None);

    public Task<Result<OrderSplitDto>> GetSplit(Guid orderId) =>
        new GetSplitHandler(Orders).HandleAsync(new GetSplitQuery(orderId), CancellationToken.None);
}

internal sealed class FixedTimeProvider : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 10, 27, 9, 15, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;
}
