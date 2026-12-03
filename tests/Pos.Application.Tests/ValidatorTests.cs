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
    public void Add_item_quantity_must_be_positive(int quantity, bool isValid)
    {
        var command = new AddOrderItemCommand(Guid.NewGuid(), Guid.NewGuid(), quantity, null);
        var result = Validator<AddOrderItemCommand>().Validate(command);

        Assert.Equal(isValid, result.IsValid);
    }

    [Fact]
    public void Add_item_requires_the_menu_item_id()
    {
        var command = new AddOrderItemCommand(Guid.NewGuid(), Guid.Empty, 1, null);
        var result = Validator<AddOrderItemCommand>().Validate(command);

        Assert.Equal(["MenuItemId"], result.Errors.Select(e => e.PropertyName));
    }

    [Theory]
    [InlineData("0.00", true)]
    [InlineData("9999999999.99", true)]
    [InlineData("-0.01", false)]
    [InlineData("10000000000.00", false)]
    public void Menu_item_price_must_fit_the_money_column_and_not_be_negative(string price, bool isValid)
    {
        var command = new CreateMenuItemCommand("Tea", Money.Usd(ParseDecimal(price)));
        var result = Validator<CreateMenuItemCommand>().Validate(command);

        Assert.Equal(isValid, result.IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Menu_item_name_is_required(string name)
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
    public void List_orders_paging_must_be_in_range(int page, int pageSize, bool isValid)
    {
        var query = new ListOrdersQuery(null, null, page, pageSize);
        var result = Validator<ListOrdersQuery>().Validate(query);

        Assert.Equal(isValid, result.IsValid);
    }

    [Fact]
    public void List_orders_status_must_be_a_known_status()
    {
        var query = new ListOrdersQuery(null, (OrderStatus)42, 1, 20);
        var result = Validator<ListOrdersQuery>().Validate(query);

        Assert.Equal(["Status"], result.Errors.Select(e => e.PropertyName));
    }

    [Theory]
    [InlineData("15", null, true)]
    [InlineData("100", null, true)]
    [InlineData("100.0001", null, false)]
    [InlineData(null, "2.50", true)]
    [InlineData(null, "0.00", true)]
    [InlineData(null, "9999999999.99", true)]
    [InlineData(null, null, false)]
    [InlineData("15", "2.50", false)]
    [InlineData(null, "-0.01", false)]
    [InlineData(null, "10000000000.00", false)]
    public void Discount_has_exactly_one_of_rate_up_to_100_or_amount_and_the_amount_fits(string? rate, string? amount, bool isValid)
    {
        Percentage? discountRate = rate is null ? null : new Percentage(ParseDecimal(rate));
        Money? discountAmount = amount is null ? null : Money.Usd(ParseDecimal(amount));
        var command = new ApplyDiscountCommand(Guid.NewGuid(), discountRate, discountAmount);
        var result = Validator<ApplyDiscountCommand>().Validate(command);

        Assert.Equal(isValid, result.IsValid);
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("999.9999", true)]
    [InlineData("1000", false)]
    public void Tip_rate_must_fit_the_percentage_column(string rate, bool isValid)
    {
        var command = new SetTipCommand(Guid.NewGuid(), new Percentage(ParseDecimal(rate)));
        var result = Validator<SetTipCommand>().Validate(command);

        Assert.Equal(isValid, result.IsValid);
    }

    [Fact]
    public void Payment_method_must_be_a_known_method()
    {
        var command = new SetPaymentMethodCommand(Guid.NewGuid(), (PaymentMethod)42);
        var result = Validator<SetPaymentMethodCommand>().Validate(command);

        Assert.Equal(["PaymentMethod"], result.Errors.Select(e => e.PropertyName));
    }

    /// <summary>
    /// Shapes for the split by item body. Part counts, empty parts and which items are in them are the order's rules
    /// (422), so one part or an empty part is a valid shape here.
    /// </summary>
    public static TheoryData<string, bool> SplitShapes => new()
    {
        { "two-parts", true },
        { "one-part", true },
        { "no-parts", true },
        { "empty-part", true },
        { "parts-null", false },
        { "part-null", false },
        { "item-id-empty", false },
    };

    [Theory]
    [MemberData(nameof(SplitShapes))]
    public void Save_and_preview_split_check_the_shape_only(string shape, bool isValid)
    {
        var (orderId, parts) = SplitShape(shape);
        var command = new SaveSplitCommand(orderId, parts);
        var query = new PreviewSplitQuery(orderId, parts);

        Assert.Equal(isValid, Validator<SaveSplitCommand>().Validate(command).IsValid);
        Assert.Equal(isValid, Validator<PreviewSplitQuery>().Validate(query).IsValid);
    }

    private static (Guid OrderId, IReadOnlyList<IReadOnlyList<Guid>?>? Parts) SplitShape(string shape)
    {
        Guid[] a = [Guid.NewGuid()];
        Guid[] b = [Guid.NewGuid(), Guid.NewGuid()];
        return shape switch
        {
            "two-parts" => (Guid.NewGuid(), [a, b]),
            "one-part" => (Guid.NewGuid(), [a]),
            "no-parts" => (Guid.NewGuid(), []),
            "empty-part" => (Guid.NewGuid(), [a, []]),
            "parts-null" => (Guid.NewGuid(), null),
            "part-null" => (Guid.NewGuid(), [a, null]),
            _ => (Guid.NewGuid(), [a, [Guid.NewGuid(), Guid.Empty]]),
        };
    }

    [Theory]
    [InlineData(int.MinValue, false)]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(int.MaxValue, true)]
    public void Changed_item_quantity_must_be_positive(int quantity, bool isValid)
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
    public void Even_split_is_between_1_and_20_parts(int parts, bool isValid)
    {
        var query = new SplitOrderEvenlyQuery(Guid.NewGuid(), parts);

        Assert.Equal(isValid, Validator<SplitOrderEvenlyQuery>().Validate(query).IsValid);
    }

    private IValidator<T> Validator<T>() => _services.GetRequiredService<IValidator<T>>();

    private static decimal ParseDecimal(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);
}
