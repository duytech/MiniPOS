using System.Globalization;
using Pos.Domain.Common;
using Pos.Domain.Orders;

namespace Pos.Domain.Tests;

public class OrderRulesTests
{
    [Fact]
    public void IsOpen_OpenOrder_ReturnsTrue()
    {
        var order = TestOrders.New();

        var isOpen = order.IsOpen();

        Assert.True(isOpen);
    }

    [Theory]
    [InlineData(OrderStatus.Paid)]
    [InlineData(OrderStatus.Cancelled)]
    public void IsOpen_ClosedOrder_ReturnsFalse(OrderStatus status)
    {
        var order = TestOrders.New();
        order.Status = status;

        var isOpen = order.IsOpen();

        Assert.False(isOpen);
    }

    [Theory]
    [InlineData(OrderStatus.Paid)]
    [InlineData(OrderStatus.Cancelled)]
    public void NotOpen_ClosedStatus_NamesTheStatus(OrderStatus status)
    {
        var error = OrderErrors.NotOpen(status);

        Assert.Equal(ErrorCode.OrderNotOpen, error.Code);
        Assert.Equal($"The order is {status}; only an open order can be changed.", error.Message);
    }

    [Theory]
    [InlineData("7.70", true)]
    [InlineData("7.69", true)]
    [InlineData("7.71", false)]
    public void IsWithinSubtotal_FixedDiscount_IsTrueUpToTheSubtotal(string discount, bool isExpectedWithin)
    {
        var discountAmount = Money.Usd(decimal.Parse(discount, CultureInfo.InvariantCulture));

        var isWithin = OrderRules.IsWithinSubtotal(discountAmount, Money.Usd(7.70m));

        Assert.Equal(isExpectedWithin, isWithin);
    }

    [Fact]
    public void DiscountExceedsSubtotal_DiscountAboveSubtotal_NamesBothAmounts()
    {
        var applying = OrderErrors.DiscountExceedsSubtotal(Money.Usd(7.71m), Money.Usd(7.70m));

        Assert.Equal(ErrorCode.DiscountExceedsSubtotal, applying.Code);
        Assert.Equal("A discount of 7.71 USD is more than the subtotal of 7.70 USD.", applying.Message);
    }

    [Fact]
    public void DiscountExceedsNewSubtotal_ChangeLeavingSmallerSubtotal_NamesTheChange()
    {
        var removing = OrderErrors.DiscountExceedsNewSubtotal("Removing the item", Money.Usd(7.71m), Money.Usd(7.70m));

        Assert.Equal(ErrorCode.DiscountExceedsSubtotal, removing.Code);
        Assert.Equal(
            "Removing the item would leave a subtotal of 7.70 USD, less than the discount of 7.71 USD. " +
            "Change or remove the discount first.",
            removing.Message);
    }
}
