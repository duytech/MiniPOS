# Unit Test Standards

Rules for unit tests in `tests/Pos.Domain.Tests` and `tests/Pos.Application.Tests`. Naming and readability rules in
`docs/coding-standards.md` apply to tests too. Some existing tests predate these rules: follow this file, not the
surrounding code.

The rules follow Microsoft's
[Unit testing best practices for .NET](https://learn.microsoft.com/en-us/dotnet/core/testing/unit-testing-best-practices),
adapted to this repo.

## 1. Arrange – Act – Assert

Every test (`tests/Pos.Domain.Tests`, `tests/Pos.Application.Tests`) has three blocks in this order, separated by one
blank line, with no blank line inside a block and no `// Arrange` comments:
- Arrange: build the objects and data, including calls made only to bring an object into the state the test needs.
- Act: **one** call to the method under test, its result in a variable (no variable when it returns nothing). A
  second line may unwrap that result: `var result = addItemResult.Data!;`.
- Assert: only assertions, on that variable or on state. The method under test is not called again here.

A test with nothing to arrange has two blocks. Tests that differ only by input are one `[Theory]`; a test that would
need two Acts is two tests. A call that must throw is checked with `Assert.Throws(() => …)`, which is Act and Assert
in one statement.

| Do | Don't |
|----|-------|
| `var order = OrderWith(11.50m, Percentage.Zero);`<br>`order.DiscountRate = new Percentage(15m);`<br><br>`var totals = OrderPricing.CalculateTotals(order);`<br><br>`Assert.Equal(Money.Usd(1.73m), totals.Discount);` | `var order = OrderWith(11.50m, Percentage.Zero);`<br><br>`order.DiscountRate = new Percentage(15m);`<br><br>`var totals = OrderPricing.CalculateTotals(order);`<br>`Assert.Equal(Money.Usd(1.73m), totals.Discount);` |
| `var error = OrderSplitting.Split(order, parts).Error!;`<br><br>`Assert.Equal(ErrorCode.InvalidSplit, error.Code);` | `Assert.Equal(ErrorCode.InvalidSplit, OrderSplitting.Split(order, parts).Error!.Code);` |

## 2. No logic in a test

A test method has no `if`, `switch`, loop or `?:`. A test that would branch is two tests, or a `[Theory]` whose data
holds the values directly (`TheoryData<Percentage?, Money?, bool>`, not a string the test turns into a value). When a
`[Theory]` runs a different call per row, the row names a key of a static dictionary of lambdas and the test calls
`Changes[change](...)`. Loops are fine in the method that builds `TheoryData` and in helpers that set up data.

| Do | Don't |
|----|-------|
| `order.TipRate = tipRate;` with `tipRate` from `TheoryData` | `if (hasTip) { order.TipRate = new Percentage(18m); }` |
| Two tests: `Close_PayWithLocalTime_KeepsPaidAtInUtc`, `Close_CancelWithLocalTime_KeepsCancelledAtInUtc` | `var stored = status == OrderStatus.Paid ? order.PaidAt : order.CancelledAt;` |

## 3. Helpers, not shared setup

Each test builds what it uses, itself or through a helper method (`OrderActions`, `TestOrders`). No test class
constructor, `IDisposable`, `IClassFixture` or `IAsyncLifetime` sets up objects for the tests. A field that only holds a
fresh helper (`private readonly OrderActions _act = new();`) is fine: xUnit creates the class again for every test.

## 4. Test through the public API

Tests call only public members. A private or internal helper is covered through the public method that uses it
(`Money.RoundDownToCent` through `OrderSplitting`, `Money.RoundToNearestCent` through `OrderPricing`), so no
`InternalsVisibleTo` and no reflection.

## 5. Name tests `Method_Scenario_ExpectedBehavior`

Three PascalCase parts joined by `_`:
- Method: the method under test (`CalculateTotals`, `Split`, `IsOpen`, `Usd`, `Validate`). For a handler, the use case
  (`AddItem`, `SaveSplit`, `Close`), since every handler method is `HandleAsync`. A `[Theory]` that runs several use
  cases is `ChangeOrder`. An operator is named in words (`Add`, `Multiply`); a constructor is `Constructor`.
- Scenario: the input or state that matters (`PercentDiscountAtMidpoint`, `ClosedOrder`, `UnknownItem`).
- ExpectedBehavior: what happens (`RoundsAwayFromZero`, `ReturnsOrderNotOpen`, `ReturnsNotFoundAndSavesNothing`).

| Do | Don't |
|----|-------|
| `CalculateTotals_PercentDiscountAtMidpoint_RoundsAwayFromZero` | `Percent_discount_is_rounded_away_from_zero_at_the_midpoint` |
| `RemoveItem_UnknownItem_ReturnsNotFoundAndSavesNothing` | `HandleAsync_UnknownItem_ReturnsNotFound` |

## 6. No magic strings

A string literal is fine where it reads as itself: an input in `[InlineData]` named by its parameter, a menu item name
(`"Pho"`), an expected message checked once. Otherwise give it a name:
- A literal used more than once in a class is a `const` (`private const string Notes = "no onions";`).
- A property name is `nameof(...)`: `[nameof(AddOrderItemCommand.MenuItemId)]`, not `["MenuItemId"]`.
- A message the code under test only passes through is read from where it is made: `OrderErrors.NotOpen(status).Message`.
  Its exact text is checked once, in the test of the code that makes it (`OrderRulesTests`).
- A `[Theory]` case key is written once, as the key of the dictionary that holds the case, and the `TheoryData` is
  built from the keys: `public static TheoryData<string> RealChanges => [.. RealChangeActions.Keys];`.
