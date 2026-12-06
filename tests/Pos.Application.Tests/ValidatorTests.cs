using System.Globalization;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Pos.Application.MenuItems.CreateMenuItem;
using Pos.Application.Orders.AddOrderItem;
using Pos.Application.Orders.ApplyDiscount;
using Pos.Application.Orders.ChangeOrderMenuItemQuantity;
using Pos.Application.Orders.ListOrders;
using Pos.Application.Orders.PreviewSplit;
using Pos.Application.Orders.SaveSplit;
using Pos.Application.Orders.SetPaymentMethod;
using Pos.Application.Orders.SetTip;
using Pos.Application.Orders.SplitOrderEvenly;
using Pos.Domain.Common;
using Pos.Domain.Orders;

namespace Pos.Application.Tests;

public class ValidatorTests
{
    private readonly IServiceProvider _services = new ServiceCollection().AddApplication().BuildServiceProvider();

    [Theory]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(1, true)]
    public void Validate_AddItemQuantity_IsValidOnlyWhenPositive(int quantity, bool isValid)
    {
        var command = new AddOrderItemCommand(Guid.NewGuid(), Guid.NewGuid(), quantity, null);

        var result = Validator<AddOrderItemCommand>().Validate(command);

        Assert.Equal(isValid, result.IsValid);
    }

    [Fact]
    public void Validate_AddItemWithoutMenuItemId_FailsOnMenuItemId()
    {
        var command = new AddOrderItemCommand(Guid.NewGuid(), Guid.Empty, 1, null);

        var result = Validator<AddOrderItemCommand>().Validate(command);

        Assert.Equal([nameof(AddOrderItemCommand.MenuItemId)], result.Errors.Select(e => e.PropertyName));
    }

    [Theory]
    [InlineData("0.00", true)]
    [InlineData("9999999999.99", true)]
    [InlineData("-0.01", false)]
    [InlineData("10000000000.00", false)]
    public void Validate_MenuItemPrice_IsValidOnlyWhenNotNegativeAndFitsColumn(string price, bool isValid)
    {
        var command = new CreateMenuItemCommand("Tea", Money.Usd(ParseDecimal(price)));

        var result = Validator<CreateMenuItemCommand>().Validate(command);

        Assert.Equal(isValid, result.IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_MenuItemBlankName_IsInvalid(string name)
    {
        var command = new CreateMenuItemCommand(name, Money.Usd(1m));

        var result = Validator<CreateMenuItemCommand>().Validate(command);

        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(1, 100, true)]
    [InlineData(0, 20, false)]
    [InlineData(1, 0, false)]
    [InlineData(1, 101, false)]
    [InlineData(int.MaxValue, 100, false)]
    public void Validate_ListOrdersPaging_IsValidOnlyInRange(int page, int pageSize, bool isValid)
    {
        var query = new ListOrdersQuery(null, null, page, pageSize);

        var result = Validator<ListOrdersQuery>().Validate(query);

        Assert.Equal(isValid, result.IsValid);
    }

    [Fact]
    public void Validate_ListOrdersUnknownStatus_FailsOnStatus()
    {
        var query = new ListOrdersQuery(null, (OrderStatus)42, 1, 20);

        var result = Validator<ListOrdersQuery>().Validate(query);

        Assert.Equal([nameof(ListOrdersQuery.Status)], result.Errors.Select(e => e.PropertyName));
    }

    public static TheoryData<Percentage?, Money?, bool> Discounts => new()
    {
        { new Percentage(15m), null, true },
        { new Percentage(100m), null, true },
        { new Percentage(100.0001m), null, false },
        { null, Money.Usd(2.50m), true },
        { null, Money.Usd(0.00m), true },
        { null, Money.Usd(9999999999.99m), true },
        { null, null, false },
        { new Percentage(15m), Money.Usd(2.50m), false },
        { null, Money.Usd(-0.01m), false },
        { null, Money.Usd(10000000000.00m), false },
    };

    [Theory]
    [MemberData(nameof(Discounts))]
    public void Validate_Discount_IsValidOnlyWithExactlyOneOfRateOrAmountThatFits(
        Percentage? discountRate, Money? discountAmount, bool isValid)
    {
        var command = new ApplyDiscountCommand(Guid.NewGuid(), discountRate, discountAmount);

        var result = Validator<ApplyDiscountCommand>().Validate(command);

        Assert.Equal(isValid, result.IsValid);
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("999.9999", true)]
    [InlineData("1000", false)]
    public void Validate_TipRate_IsValidOnlyWhenItFitsColumn(string rate, bool isValid)
    {
        var command = new SetTipCommand(Guid.NewGuid(), new Percentage(ParseDecimal(rate)));

        var result = Validator<SetTipCommand>().Validate(command);

        Assert.Equal(isValid, result.IsValid);
    }

    [Fact]
    public void Validate_UnknownPaymentMethod_FailsOnPaymentMethod()
    {
        var command = new SetPaymentMethodCommand(Guid.NewGuid(), (PaymentMethod)42);

        var result = Validator<SetPaymentMethodCommand>().Validate(command);

        Assert.Equal([nameof(SetPaymentMethodCommand.PaymentMethod)], result.Errors.Select(e => e.PropertyName));
    }

    private static readonly Guid[] OneItem = [Guid.NewGuid()];
    private static readonly Guid[] TwoItems = [Guid.NewGuid(), Guid.NewGuid()];

    /// <summary>
    /// Shapes for the split by item body. Part counts, empty parts and which items are in them are the order's rules
    /// (422), so one part or an empty part is a valid shape here.
    /// </summary>
    private static readonly Dictionary<string, (IReadOnlyList<IReadOnlyList<Guid>?>? Parts, bool IsValid)> SplitShapeCases = new()
    {
        ["two-parts"] = ([OneItem, TwoItems], true),
        ["one-part"] = ([OneItem], true),
        ["no-parts"] = ([], true),
        ["empty-part"] = ([OneItem, []], true),
        ["parts-null"] = (null, false),
        ["part-null"] = ([OneItem, null], false),
        ["item-id-empty"] = ([OneItem, [Guid.NewGuid(), Guid.Empty]], false),
    };

    public static TheoryData<string> SplitShapes => [.. SplitShapeCases.Keys];

    [Theory]
    [MemberData(nameof(SplitShapes))]
    public void Validate_SaveSplitShape_ChecksShapeOnly(string shape)
    {
        var (parts, isValid) = SplitShapeCases[shape];
        var command = new SaveSplitCommand(Guid.NewGuid(), parts);

        var result = Validator<SaveSplitCommand>().Validate(command);

        Assert.Equal(isValid, result.IsValid);
    }

    [Theory]
    [MemberData(nameof(SplitShapes))]
    public void Validate_PreviewSplitShape_ChecksShapeOnly(string shape)
    {
        var (parts, isValid) = SplitShapeCases[shape];
        var query = new PreviewSplitQuery(Guid.NewGuid(), parts);

        var result = Validator<PreviewSplitQuery>().Validate(query);

        Assert.Equal(isValid, result.IsValid);
    }

    [Theory]
    [InlineData(int.MinValue, false)]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(int.MaxValue, true)]
    public void Validate_ChangedItemQuantity_IsValidOnlyWhenPositive(int quantity, bool isValid)
    {
        var command = new ChangeOrderMenuItemQuantityCommand(Guid.NewGuid(), Guid.NewGuid(), quantity);

        var result = Validator<ChangeOrderMenuItemQuantityCommand>().Validate(command);

        Assert.Equal(isValid, result.IsValid);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(20, true)]
    [InlineData(21, false)]
    [InlineData(int.MaxValue, false)]
    public void Validate_EvenSplitPartCount_IsValidOnlyFrom1To20(int parts, bool isValid)
    {
        var query = new SplitOrderEvenlyQuery(Guid.NewGuid(), parts);

        var result = Validator<SplitOrderEvenlyQuery>().Validate(query);

        Assert.Equal(isValid, result.IsValid);
    }

    private IValidator<T> Validator<T>() => _services.GetRequiredService<IValidator<T>>();

    private static decimal ParseDecimal(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);
}
