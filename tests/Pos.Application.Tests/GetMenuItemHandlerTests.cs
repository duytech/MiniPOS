using Pos.Application.MenuItems.GetMenuItem;
using Pos.Domain.Common;

namespace Pos.Application.Tests;

public class GetMenuItemHandlerTests
{

    [Fact]
    public async Task GetMenuItem_KnownId_ReturnsTheMenuItem()
    {
        var menuItems = new FakeMenuItemRepository();
        var menuItem = OrderActions.Item("Pho", 7.70m);
        menuItems.Add(menuItem);
        var handler = new GetMenuItemHandler(menuItems);

        var handlerResult = await handler.HandleAsync(new GetMenuItemQuery(menuItem.Id), CancellationToken.None);
        var result = handlerResult.Data!;

        Assert.Equal(menuItem.Id, result.Id);
        Assert.Equal("Pho", result.Name);
        Assert.Equal(Money.Usd(7.70m), result.Price);
    }

    [Fact]
    public async Task GetMenuItem_UnknownId_ReturnsMenuItemNotFound()
    {
        var handler = new GetMenuItemHandler(new FakeMenuItemRepository());

        var result = await handler.HandleAsync(new GetMenuItemQuery(Guid.NewGuid()), CancellationToken.None);

        Assert.Equal(ErrorCode.MenuItemNotFound, result.Error!.Code);
    }
}
