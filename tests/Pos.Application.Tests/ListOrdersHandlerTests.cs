using Pos.Application.Orders.ListOrders;
using Pos.Domain.Common;
using Pos.Domain.Orders;

namespace Pos.Application.Tests;

public class ListOrdersHandlerTests
{

    [Fact]
    public async Task ListOrders_OrderWithItems_SummaryTotalIsDomainTotal()
    {
        var act = new OrderActions();
        var order = act.NewOrder();
        var pho = OrderActions.Item("Pho", 7.70m);
        await act.AddItem(order.Id, pho, 2); // 15.40
        var icedTea = OrderActions.Item("Iced tea", 1.15m);
        await act.AddItem(order.Id, icedTea, 3); // 3.45
        await act.AddItem(order.Id, pho, 1, "no onions"); // 7.70
        var orders = new FakeOrderRepository();
        orders.Add(order);
        var handler = new ListOrdersHandler(orders);
        var query = new ListOrdersQuery(null, null, 1, 20);

        var handlerResult = await handler.HandleAsync(query, CancellationToken.None);
        var result = handlerResult.Data!;

        var summary = Assert.Single(result.Items);
        Assert.Equal(Money.Usd(26.55m), summary.Total);
        Assert.Equal(OrderPricing.CalculateTotals(order).Total, summary.Total);
        Assert.Equal(["Pho", "Iced tea"], summary.ItemNames);
        Assert.Equal(OrderStatus.Open, summary.Status);
        Assert.Equal(1, result.TotalCount);
    }

    [Fact]
    public async Task ListOrders_StatusSearchAndPaging_PassesThemToRepository()
    {
        var orders = new FakeOrderRepository();
        var handler = new ListOrdersHandler(orders);
        var query = new ListOrdersQuery("  #12 ", OrderStatus.Paid, 3, 10);

        var handlerResult = await handler.HandleAsync(query, CancellationToken.None);
        var result = handlerResult.Data!;

        Assert.Equal((OrderStatus.Paid, new OrderSearch("#12", 12), 3, 10), orders.LastList);
        Assert.Equal(3, result.Page);
        Assert.Equal(10, result.PageSize);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Parse_BlankSearch_ReturnsNull(string? search)
    {
        var parsed = OrderSearch.Parse(search);

        Assert.Null(parsed);
    }

    [Theory]
    [InlineData("12", 12)]
    [InlineData("#12", 12)]
    [InlineData(" #007 ", 7)]
    [InlineData("pho", null)]
    [InlineData("#", null)]
    [InlineData("12.5", null)]
    [InlineData("-12", null)]
    [InlineData("+12", null)]
    [InlineData("1 2", null)]
    [InlineData("99999999999", null)]
    public void Parse_Search_IsOrderNumberOnlyWhenWholeNumber(string search, int? number)
    {
        var parsed = OrderSearch.Parse(search);

        Assert.NotNull(parsed);
        Assert.Equal(search.Trim(), parsed.Text);
        Assert.Equal(number, parsed.Number);
    }
}
