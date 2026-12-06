# Coding Standards

Naming and readability rules for C# (`src/`, `tests/`) and TypeScript (`web/`). Some existing code predates them:
follow this file, not the surrounding code.

## 1. Methods start with a verb

Framework-required method names are exempt, such as Angular lifecycle hooks `ngOnInit` and `ngOnDestroy`. Also exempt:
static factory methods that create a value (`Money.Zero`, `OrderDto.From`, `OrderErrors.NotOpen`), `[LoggerMessage]`
log methods, and test method names: unit tests follow `docs/unit-test-standards.md`
(`Method_Scenario_ExpectedBehavior`), other tests read as behavior sentences.

| Do | Don't |
|----|-------|
| `CalculateTotals`, `AddItem`, `GetById` | `Totals`, `ItemAdd`, `ById` |
| `loadOrders`, `formatStatus` | `orders`, `statusText` |

## 2. Booleans start with `Is`, `Has`, `Have` or `Can`, or end with `-ing` or `-able`

Applies to variables, fields, properties, parameters, and methods that return a boolean. In camelCase use `is`, `has`,
`have`, `can`. Variables, fields, properties and parameters may instead end with `-ing` or `-able`.

| Do | Don't |
|----|-------|
| `IsOpen`, `HasDiscount`, `HaveItems`, `CanSplit` | `Open`, `Discounted`, `Done` |
| `isLoading`, `hasError`, `canSave` | `error`, `saveEnabled`, `valid` |
| `loading`, `editable`, `Splittable` (not methods) | `bool Splittable()`, `bool Loading()` |
| `bool IsWithinSubtotal(...)` | `bool WithinSubtotal(...)` |

A method that returns a boolean must use a prefix, which meets both rules: `Is`, `Has`, `Have` or `Can` counts as its
verb. The `-ing` and `-able` forms are not allowed for methods.

## 3. Put an operator expression in a variable before passing it or testing it

An expression with operators that involves two or more locals or calls goes into a variable named for what it holds
before it is passed as an argument to a method, function or constructor, or used as an `if` condition. Any operator
counts (`+`, `==`, `&&`, `??`, `?:`, `is`, ...). The variable may hold any number of operators. An expression inside an
object or array literal that is passed as an argument counts as passed.

How to count:
- Each local variable or parameter counts once, together with its members: `order.Total` and `order.Tip` are one.
- Each function or method call counts once: `isConflict(error)`, `decimal.Round(amount, DecimalPlaces)`.
- Constants do not count: `const` fields and locals, `static readonly` fields, enum members (`EntityState.Unchanged`),
  module-level constants in TypeScript (`SPLIT_URL`). Fields, members of `this` and literals do not count either.
  A TypeScript local declared with `const` is a variable and counts.

Stay inline:
- One local with literals or constants: `if (!isOpen)`, `Foo(count - 1)`, `if (total > MaxTotal)`,
  `if (type.IsByRef || type.IsArray)`.
- A one-line lambda passed as an argument, such as `.Where(i => i.Quantity > minQuantity)`.

| Do | Don't |
|----|-------|
| `var firstShare = amount - share * (parts - 1);`<br>`shares.Add(firstShare);` | `shares.Add(amount - share * (parts - 1));` |
| `var canAddMore = total < limit && isOpen;`<br>`if (canAddMore)` | `if (total < limit && isOpen)` |
| `const isExpected = isConflict(error) \|\| isNotFound(error);`<br>`if (isExpected)` | `if (isConflict(error) \|\| isNotFound(error))` |
| `var fullName = firstName + " " + lastName;`<br>`Greet(fullName);` | `Greet(firstName + " " + lastName);` |

## 4. Extract a block that does one job

When a loop or a few steps inside a method do one job, move them into a function named for that job. The calling
method then reads as a list of steps.

| Do | Don't |
|----|-------|
| `shares[FindIndexOfLargest(partSubtotals)] += leftover;` | `var largest = 0;`<br>`for (var i = 1; i < partSubtotals.Count; i++) { … }`<br>`shares[largest] += leftover;` |

## 5. Name a long call before passing it on

When an argument is itself a long call, put its result in a variable named for what it holds, then pass the variable.
A call (method, function or constructor, `new` included) is long when it has two or more arguments, spans more than one
line, or nests calls two or more levels deep inside the argument. A lambda passed as an argument is not a call: the
calls inside its body follow this rule on their own.

Stay inline:
- Calls with no argument or one argument that read at a glance, such as static factories:
  `Result.Ok(OrderDto.From(order))`, `Result.Fail<OrderDto>(NotFoundErrors.Order(id))`.
- A one-line LINQ chain passed to a DTO constructor or factory: `order.Items.Select(OrderMenuItemDto.From).ToList()`.
- In a test assertion (`Assert.*`, `expect(...)`): one one-line call passed straight in, when none of its own arguments
  is a long call: `Assert.Equal(3, Assert.Single(order.Items).Quantity)`,
  `Assert.Equal(Usd(33.34m, 33.33m, 33.33m), parts.Select(p => p.Total))`. Not inline:
  `Assert.Equal(code, Sum(parts, [Part(a, b), Part(c)]))`, since `Part(a, b)` is long.
  An awaited call is never passed straight in: it follows rule 8. The method under test is never passed straight in
  either: it is the Act (`docs/unit-test-standards.md`).
- RxJS operators inside `pipe(...)`; the pipeline itself, when passed on (e.g. to `toSignal`), is a long call.

| Do | Don't |
|----|-------|
| `var command = new AddOrderItemCommand(id, menuItemId, quantity, notes);`<br>`await handler.HandleAsync(command, cancellationToken);` | `await handler.HandleAsync(new AddOrderItemCommand(id, menuItemId, quantity, notes), cancellationToken);` |
| `var splitParts = Enumerable.Range(0, parts)`<br>`    .Select(i => new SplitPart(…))`<br>`    .ToList();`<br>`return Result.Ok<IReadOnlyList<SplitPart>>(splitParts);` | `return Result.Ok<IReadOnlyList<SplitPart>>(Enumerable.Range(0, parts)`<br>`    .Select(i => new SplitPart(…))`<br>`    .ToList());` |

## 6. Name a lambda that spans lines

C# only. When a lambda spans more than one line or has a block body `{ … }`, move it into a local function named for
what it does or returns, then use the function. A cast such as `(Func<…>)` that the lambda needed is replaced by the
local function's return type.

A lambda that is the whole body of a named local function, as in `TipRequest(int rate) => async () => { … }`, is
already named: do not nest another local function inside it.

Stay inline: one-line expression lambdas, such as `items.Select(i => i.Id)` or `.Where(r => r.Error is null)`.

| Do | Don't |
|----|-------|
| `Func<Task<(ErrorCode?, string)>> TipRequest(int rate) => async () =>`<br>`{`<br>`    using var response = await _client.SetTipAsync(orderId, rate);`<br>`    var outcome = await response.OutcomeAsync();`<br>`    return (outcome, …);`<br>`};`<br>`var tipRequests = Enumerable.Range(1, n).Select(TipRequest);` | `var tipRequests = Enumerable.Range(1, n)`<br>`    .Select(rate => (Func<Task<(ErrorCode?, string)>>)(async () =>`<br>`    {`<br>`        using var response = await _client.SetTipAsync(orderId, rate);`<br>`        return (await response.OutcomeAsync(), …);`<br>`    }));` |

## 7. Name a string when it is SQL

SQL text (a query or a subquery) is not passed straight to a method, function or constructor. Put it in a constant or
variable named for what the query returns, ending in `Sql`, then pass the name. Fixed text goes in a `const` (a class
constant when more than one method uses it); text built with interpolation goes in a local variable.

Stay inline: a column name or an SQL expression that is not a query, such as `"status"` or `"paid_at IS NOT NULL"`.

| Do | Don't |
|----|-------|
| `private const string TotalQuantitySql =`<br>`    "(SELECT SUM(quantity)::int FROM order_menu_items WHERE order_id = o.id)";`<br>`var storedQuantity = await StoredAsync<int>(orderId, TotalQuantitySql);` | `var storedQuantity = await StoredAsync<int>(`<br>`    orderId, "(SELECT SUM(quantity)::int FROM order_menu_items WHERE order_id = o.id)");` |

## 8. Put an awaited result in a variable before using it

The result of `await` is not passed as an argument to a method, function or constructor, and is not the target of a
member access or call: `(await x).Data`, `(await x).AssertSuccessAsync()`. Put it in a variable named for what it
holds, then use the variable. Test assertions (`Assert.*`, `expect(...)`) are no exception. An `await` inside string
interpolation, or inside a tuple, object or array literal, counts too: `return (await response.OutcomeAsync(), rate);`
names the outcome first. Nor is the result an operand of any operator, casts and the null-forgiving `!` included:
`(int)(await x)!`, `(await x) as T`, `await x is null`, `await x == y`.

Stay inline: `await x;` as a statement, `var y = await x;`, `using var y = await x;` and a reassignment
`y = await x;`, `return await x;`, a switch-expression or `?:` arm (`"Paid" => await ...`), and an `if` or `while`
condition (`if (await IsReadyAsync())`, `while (await reader.ReadAsync())`). The body of a lambda follows this rule
on its own.

When an `await` moves out of `&&`, `||` or `??`, it must still run only when needed: put it in a `?:` arm or an `if`,
not in a variable before the expression, which would always run it.

| Do | Don't |
|----|-------|
| `var tipResponse = await _client.SetTipAsync(orderId, 18m);`<br>`await tipResponse.AssertSuccessAsync();` | `await (await _client.SetTipAsync(orderId, 18m)).AssertSuccessAsync();` |
| `var isPaid = await StoredAsync<bool>(orderId, "paid_at IS NOT NULL");`<br>`Assert.True(isPaid);` | `Assert.True(await StoredAsync<bool>(orderId, "paid_at IS NOT NULL"));` |
| `const partCount = await selectedLabel(partCountSelect);`<br>`expect(partCount).toBe('2');` | `expect(await selectedLabel(partCountSelect)).toBe('2');` |
| `var blockedCount = await countBlocked.ExecuteScalarAsync();`<br>`var isEveryRequestBlocked = (int)blockedCount! == running.Count;` | `var isEveryRequestBlocked = (int)(await countBlocked.ExecuteScalarAsync())! == running.Count;` |
| `var error = await validators.FirstErrorAsync(command, cancellationToken);`<br>`if (error is not null)` | `if (await validators.FirstErrorAsync(command, cancellationToken) is { } error)` |
| `var menuItem = cached is not null ? cached : await repository.GetAsync(id, cancellationToken);` | `var menuItem = cached ?? await repository.GetAsync(id, cancellationToken);`<br>or, always loading: `var loaded = await repository.GetAsync(id, cancellationToken);`<br>`var menuItem = cached ?? loaded;` |

## 9. Pass the property, not the whole object

A method that uses only one property of an object takes that property, not the whole object. The caller reads the
property; the method's signature then says what it really depends on. Not covered: a signature fixed by an interface,
an override or a framework (`HandleAsync(command)`, a JSON converter's `Write`); a method that passes the object on to
another method, or calls a method on it (`req.flush(...)`); a `Money` that is only read for its `Amount` in Domain,
since Domain signatures never take a raw `decimal`; a Domain rule written as an extension method on the entity it
describes (`OrderRules.IsOpen(this Order order)`, called as `order.IsOpen()`), since the call reads like the domain.

| Do | Don't |
|----|-------|
| `FindDiscountError(order, command.Amount)` | `FindDiscountError(order, command)` that reads only `command.Amount` |
| `(click)="removeItem(item.id)"`, `removeItem(itemId: string)` | `(click)="removeItem(item)"`, `removeItem(item: OrderMenuItem)` that reads only `item.id` |
