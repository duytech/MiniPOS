using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Pos.Domain.Common;
using Pos.Infrastructure.Persistence;

namespace Pos.Api.IntegrationTests;

/// <summary>
/// Discount, tip, payment method, pay and cancel requests racing each other and add-item requests on the same order.
/// The invariant: no 5xx, every rejected request is a conflict (or a broken rule once a racing request closed the
/// order), and the stored row shows exactly the accepted changes.
/// </summary>
public class ConcurrentOrderAdjustmentTests(PosApiFactory factory) : IClassFixture<PosApiFactory>
{
    private const int ConcurrentRequests = 10;

    private const string TotalQuantitySql = "(SELECT SUM(quantity)::int FROM order_menu_items WHERE order_id = o.id)";

    private const string ItemQuantitiesSql =
        "(SELECT COALESCE(string_agg(id::text || ':' || quantity, ',' ORDER BY id::text COLLATE \"C\"), '') " +
        "FROM order_menu_items WHERE order_id = o.id)";

    private const string ItemIdsSql =
        "(SELECT COALESCE(string_agg(id::text, ',' ORDER BY id::text COLLATE \"C\"), '') FROM order_menu_items WHERE order_id = o.id)";

    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Parallel_tips_store_the_rate_of_an_accepted_request()
    {
        var (orderId, _) = await OrderWithOneItemAsync();

        Func<Task<(ErrorCode?, string)>> TipRequest(int rate) => async () =>
        {
            using var response = await _client.SetTipAsync(orderId, rate);
            var outcome = await response.OutcomeAsync();
            return (outcome, rate.ToString(CultureInfo.InvariantCulture));
        };

        var tipRequests = Enumerable.Range(1, ConcurrentRequests).Select(TipRequest);
        var results = await ConcurrentlyAsync(tipRequests);

        var accepted = AssertOnlyOkOrConflict(results);
        var storedTipRate = await StoredAsync<string>(orderId, "tip_rate::int::text");
        Assert.Contains(storedTipRate, accepted);
    }

    [Fact]
    public async Task Parallel_discounts_store_the_rate_of_an_accepted_request()
    {
        var (orderId, _) = await OrderWithOneItemAsync();

        Func<Task<(ErrorCode?, string)>> DiscountRequest(int rate) => async () =>
        {
            using var response = await _client.ApplyDiscountAsync(orderId, new { rate });
            var outcome = await response.OutcomeAsync();
            return (outcome, rate.ToString(CultureInfo.InvariantCulture));
        };

        var discountRequests = Enumerable.Range(1, ConcurrentRequests).Select(DiscountRequest);
        var results = await ConcurrentlyAsync(discountRequests);

        var accepted = AssertOnlyOkOrConflict(results);
        var storedDiscountRate = await StoredAsync<string>(orderId, "discount_rate::int::text");
        Assert.Contains(storedDiscountRate, accepted);
        var storedDiscountAmount = await StoredAsync<decimal?>(orderId, "discount_amount");
        Assert.Null(storedDiscountAmount);
    }

    public static TheoryData<string> Changes => ["apply-discount", "remove-discount", "set-tip", "remove-tip", "card"];

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task Parallel_changes_and_add_items_lose_neither(string change)
    {
        var (orderId, menuItemId) = await OrderWithOneItemAsync();
        if (change == "remove-discount")
        {
            var applyDiscountResponse = await _client.ApplyDiscountAsync(orderId, new { rate = 10 });
            await applyDiscountResponse.AssertSuccessAsync();
        }

        if (change == "remove-tip")
        {
            var setTipResponse = await _client.SetTipAsync(orderId, 15m);
            await setTipResponse.AssertSuccessAsync();
        }


        var requests = Enumerable.Range(0, ConcurrentRequests).SelectMany(_ => new Func<Task<(ErrorCode?, string)>>[]
        {
            async () =>
            {
                using var response = await _client.AddItemAsync(orderId, menuItemId, 1);
                var outcome = await response.OutcomeAsync();
                return (outcome, "add");
            },
            async () =>
            {
                using var response = await SendChangeAsync(change, orderId);
                var outcome = await response.OutcomeAsync();
                return (outcome, change);
            },
        });
        var results = await ConcurrentlyAsync(requests);

        var accepted = AssertOnlyOkOrConflict(results);
        var storedQuantity = await StoredAsync<int>(orderId, TotalQuantitySql);
        Assert.Equal(1 + accepted.Count(a => a == "add"), storedQuantity);
        if (accepted.Contains(change))
        {
            var (column, expected) = change switch
            {
                "apply-discount" => ("discount_rate::int::text", "10"),
                "remove-discount" => ("COALESCE(discount_rate::text, 'none')", "none"),
                "set-tip" => ("tip_rate::int::text", "18"),
                "remove-tip" => ("COALESCE(tip_rate::text, 'none')", "none"),
                _ => ("payment_method", "Card"),
            };
            var storedValue = await StoredAsync<string>(orderId, column);
            Assert.Equal(expected, storedValue);
        }
    }

    [Fact]
    public async Task Parallel_removals_of_different_items_delete_exactly_the_accepted_items()
    {
        var orderId = await _client.CreateOrderAsync();
        var itemIds = await AddDistinctLinesAsync(orderId, ConcurrentRequests);

        var results = await ConcurrentlyAsync(itemIds.Select(itemId => (Func<Task<(ErrorCode?, string)>>)(async () =>
        {
            using var response = await _client.RemoveItemAsync(orderId, itemId);
            var outcome = await response.OutcomeAsync();
            return (outcome, itemId.ToString());
        })));

        var accepted = AssertOnlyOkOrConflict(results);
        var expected = itemIds.Select(id => id.ToString()).Except(accepted).Order(StringComparer.Ordinal);
        var storedItemIds = await StoredItemIdsAsync(orderId);
        Assert.Equal(string.Join(",", expected), storedItemIds);
    }

    [Fact]
    public async Task Parallel_item_removals_and_add_items_lose_neither()
    {
        var (orderId, menuItemId) = await OrderWithOneItemAsync();
        var removableItemIds = await AddDistinctLinesAsync(orderId, ConcurrentRequests);

        var requests = removableItemIds.SelectMany(itemId => new Func<Task<(ErrorCode?, string)>>[]
        {
            async () =>
            {
                using var response = await _client.AddItemAsync(orderId, menuItemId, 1);
                var outcome = await response.OutcomeAsync();
                return (outcome, "add");
            },
            async () =>
            {
                using var response = await _client.RemoveItemAsync(orderId, itemId);
                var outcome = await response.OutcomeAsync();
                return (outcome, itemId.ToString());
            },
        });
        var results = await ConcurrentlyAsync(requests);

        var accepted = AssertOnlyOkOrConflict(results);
        var menuItemQuantitySql =
            $"(SELECT quantity FROM order_menu_items WHERE order_id = o.id AND menu_item_id = '{menuItemId}')";
        var storedQuantity = await StoredAsync<int>(orderId, menuItemQuantitySql);
        Assert.Equal(1 + accepted.Count(a => a == "add"), storedQuantity);
        var storedItemIdList = await StoredItemIdsAsync(orderId);
        var storedItemIds = storedItemIdList.Split(',');
        var expectedRemaining = removableItemIds.Select(id => id.ToString()).Except(accepted);
        Assert.Equal(
            expectedRemaining.Order(StringComparer.Ordinal),
            storedItemIds.Where(id => removableItemIds.Contains(Guid.Parse(id))).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Subtotal 11.50 (Pho 9.50 + Tea 2.00). A fixed 5.00 discount and removing Pho are each fine alone, but not both:
    /// whatever the interleaving, the stored discount must never be more than the stored subtotal.
    /// </summary>
    [Fact]
    public async Task Item_removal_racing_a_fixed_discount_never_leaves_the_discount_above_the_subtotal()
    {
        var (orderId, _) = await OrderWithOneItemAsync();
        var teaId = await _client.CreateMenuItemAsync("Tea", 2.00m);
        var addItemResponse = await _client.AddItemAsync(orderId, teaId, 1);
        await addItemResponse.AssertSuccessAsync();
        const string phoItemIdSql = "(SELECT id::text FROM order_menu_items WHERE order_id = o.id AND unit_price = 9.50)";
        var storedPhoItemId = await StoredAsync<string>(orderId, phoItemIdSql);
        var phoItemId = Guid.Parse(storedPhoItemId);

        var requests = Enumerable.Range(0, ConcurrentRequests).Select(_ => (Func<Task<(ErrorCode?, string)>>)(async () =>
            {
                using var response = await _client.ApplyDiscountAsync(orderId, new { amount = 5.00m });
                var outcome = await response.OutcomeAsync();
                return (outcome, "discount");
            }))
            .Append(async () =>
            {
                using var response = await _client.RemoveItemAsync(orderId, phoItemId);
                var outcome = await response.OutcomeAsync();
                return (outcome, "remove");
            });
        var results = await ConcurrentlyAsync(requests);

        var unexpected = results.Where(r => r.Item1 is not (null or ErrorCode.ConcurrentChange or ErrorCode.DataConflict or ErrorCode.OrderNotOpen or ErrorCode.DiscountExceedsSubtotal)).ToList();
        Assert.Empty(unexpected);
        var order = await _client.GetOrderAsync(orderId);
        var hasRemovedPho = results.Any(r => r is (null, "remove"));
        var isDiscounted = results.Any(r => r is (null, "discount"));
        Assert.Equal(!hasRemovedPho, isDiscounted);
        Assert.Equal(hasRemovedPho ? "2.00" : "11.50", order.Money("subtotal"));
        Assert.Equal(isDiscounted ? "5.00" : "0.00", order.Money("discount"));
    }

    [Fact]
    public async Task Parallel_quantity_changes_of_different_items_store_exactly_the_accepted_quantities()
    {
        var orderId = await _client.CreateOrderAsync();
        var itemIds = await AddDistinctLinesAsync(orderId, ConcurrentRequests);

        var results = await ConcurrentlyAsync(itemIds.Select(itemId => (Func<Task<(ErrorCode?, string)>>)(async () =>
        {
            using var response = await _client.ChangeItemQuantityAsync(orderId, itemId, 5);
            var outcome = await response.OutcomeAsync();
            return (outcome, itemId.ToString());
        })));

        var accepted = AssertOnlyOkOrConflict(results);
        var expected = itemIds
            .Select(id => $"{id}:{(accepted.Contains(id.ToString()) ? 5 : 1)}")
            .Order(StringComparer.Ordinal);
        var storedQuantities = await StoredItemQuantitiesAsync(orderId);
        Assert.Equal(string.Join(",", expected), storedQuantities);
    }

    [Fact]
    public async Task Parallel_quantity_changes_and_add_items_lose_neither()
    {
        var (orderId, menuItemId) = await OrderWithOneItemAsync();
        var changedItemIds = await AddDistinctLinesAsync(orderId, ConcurrentRequests);

        var requests = changedItemIds.SelectMany(itemId => new Func<Task<(ErrorCode?, string)>>[]
        {
            async () =>
            {
                using var response = await _client.AddItemAsync(orderId, menuItemId, 1);
                var outcome = await response.OutcomeAsync();
                return (outcome, "add");
            },
            async () =>
            {
                using var response = await _client.ChangeItemQuantityAsync(orderId, itemId, 4);
                var outcome = await response.OutcomeAsync();
                return (outcome, itemId.ToString());
            },
        });
        var results = await ConcurrentlyAsync(requests);

        var accepted = AssertOnlyOkOrConflict(results);
        var menuItemQuantitySql =
            $"(SELECT quantity FROM order_menu_items WHERE order_id = o.id AND menu_item_id = '{menuItemId}')";
        var storedQuantity = await StoredAsync<int>(orderId, menuItemQuantitySql);
        Assert.Equal(1 + accepted.Count(a => a == "add"), storedQuantity);
        var expected = changedItemIds
            .Select(id => $"{id}:{(accepted.Contains(id.ToString()) ? 4 : 1)}")
            .Order(StringComparer.Ordinal);
        var storedQuantities = await StoredItemQuantitiesAsync(orderId);
        var stored = storedQuantities.Split(',')
            .Where(entry => changedItemIds.Contains(Guid.Parse(entry.Split(':')[0])));
        Assert.Equal(expected, stored.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Bun cha 9.50 × 2 = 19.00. A fixed 10.00 discount and lowering Bun cha to 1 (subtotal 9.50) are each fine alone,
    /// but not both: whatever the interleaving, the stored discount must never be more than the stored subtotal.
    /// </summary>
    [Fact]
    public async Task Quantity_decrease_racing_a_fixed_discount_never_leaves_the_discount_above_the_subtotal()
    {
        var (orderId, menuItemId) = await OrderWithOneItemAsync();
        var addItemResponse = await _client.AddItemAsync(orderId, menuItemId, 1);
        await addItemResponse.AssertSuccessAsync();
        const string itemIdSql = "(SELECT id::text FROM order_menu_items WHERE order_id = o.id)";
        var storedItemId = await StoredAsync<string>(orderId, itemIdSql);
        var itemId = Guid.Parse(storedItemId);

        var requests = Enumerable.Range(0, ConcurrentRequests).Select(_ => (Func<Task<(ErrorCode?, string)>>)(async () =>
            {
                using var response = await _client.ApplyDiscountAsync(orderId, new { amount = 10.00m });
                var outcome = await response.OutcomeAsync();
                return (outcome, "discount");
            }))
            .Append(async () =>
            {
                using var response = await _client.ChangeItemQuantityAsync(orderId, itemId, 1);
                var outcome = await response.OutcomeAsync();
                return (outcome, "decrease");
            });
        var results = await ConcurrentlyAsync(requests);

        var unexpected = results.Where(r => r.Item1 is not (null or ErrorCode.ConcurrentChange or ErrorCode.DataConflict or ErrorCode.OrderNotOpen or ErrorCode.DiscountExceedsSubtotal)).ToList();
        Assert.Empty(unexpected);
        var order = await _client.GetOrderAsync(orderId);
        var isDecreased = results.Any(r => r is (null, "decrease"));
        var isDiscounted = results.Any(r => r is (null, "discount"));
        Assert.Equal(!isDecreased, isDiscounted);
        Assert.Equal(isDecreased ? "9.50" : "19.00", order.Money("subtotal"));
        Assert.Equal(isDiscounted ? "10.00" : "0.00", order.Money("discount"));
    }

    /// <summary>
    /// Every pay would succeed alone; together exactly one wins. All of them load the open order before any commits
    /// (<see cref="OrderRace"/>), so every other one loses the race on the concurrency token.
    /// </summary>
    [Fact]
    public async Task Parallel_pays_accept_exactly_one()
    {
        var (orderId, _) = await OrderWithOneItemAsync();

        var pays = Enumerable.Range(0, ConcurrentRequests)
            .Select(_ => (Func<Task<(ErrorCode?, string)>>)(async () =>
            {
                using var response = await _client.PayOrderAsync(orderId);
                var outcome = await response.OutcomeAsync();
                return (outcome, "pay");
            }));
        var results = await OrderRace.RunAsync(factory.ConnectionString, orderId, pays);

        var accepted = AssertOnlyOkOrConflict(results);
        Assert.Single(accepted);
        var storedStatus = await StoredAsync<string>(orderId, "status");
        Assert.Equal("Paid", storedStatus);
        var isPaidAtSet = await StoredAsync<bool>(orderId, "paid_at IS NOT NULL");
        Assert.True(isPaidAtSet);
        var isCancelledAtEmpty = await StoredAsync<bool>(orderId, "cancelled_at IS NULL");
        Assert.True(isCancelledAtEmpty);
    }

    /// <summary>All of them load the open order before any commits (<see cref="OrderRace"/>), so every loser loses on the
    /// concurrency token, not by finding the order already closed.</summary>
    [Fact]
    public async Task Parallel_pays_and_cancels_accept_exactly_one_and_store_its_status()
    {
        var (orderId, _) = await OrderWithOneItemAsync();

        var paysAndCancels = Enumerable.Range(0, ConcurrentRequests / 2)
            .SelectMany(_ => new Func<Task<(ErrorCode?, string)>>[]
            {
                async () =>
                {
                    using var response = await _client.PayOrderAsync(orderId);
                    var outcome = await response.OutcomeAsync();
                    return (outcome, "Paid");
                },
                async () =>
                {
                    using var response = await _client.CancelOrderAsync(orderId);
                    var outcome = await response.OutcomeAsync();
                    return (outcome, "Cancelled");
                },
            });
        var results = await OrderRace.RunAsync(factory.ConnectionString, orderId, paysAndCancels);

        var winner = Assert.Single(AssertOnlyOkOrConflict(results));
        Assert.All(results.Where(r => r.Item1 is not null), r => Assert.Equal(ErrorCode.ConcurrentChange, r.Item1));
        var storedStatus = await StoredAsync<string>(orderId, "status");
        Assert.Equal(winner, storedStatus);
        var isPaidAtSet = await StoredAsync<bool>(orderId, "paid_at IS NOT NULL");
        Assert.Equal(winner == "Paid", isPaidAtSet);
        var isCancelledAtSet = await StoredAsync<bool>(orderId, "cancelled_at IS NOT NULL");
        Assert.Equal(winner == "Cancelled", isCancelledAtSet);
    }

    /// <summary>Adds that commit before the pay are kept; adds that load the paid order are OrderNotOpen; nothing is lost.</summary>
    [Fact]
    public async Task Pay_racing_add_items_keeps_exactly_the_accepted_adds()
    {
        var (orderId, menuItemId) = await OrderWithOneItemAsync();

        var requests = Enumerable.Range(0, ConcurrentRequests)
            .Select(_ => (Func<Task<(ErrorCode?, string)>>)(async () =>
            {
                using var response = await _client.AddItemAsync(orderId, menuItemId, 1);
                var outcome = await response.OutcomeAsync();
                return (outcome, "add");
            }))
            .Append(async () =>
            {
                using var response = await _client.PayOrderAsync(orderId);
                var outcome = await response.OutcomeAsync();
                return (outcome, "pay");
            });
        var results = await ConcurrentlyAsync(requests);

        var accepted = AssertOnlySuccessConflictOrOrderNotOpen(results);
        var storedQuantity = await StoredAsync<int>(orderId, TotalQuantitySql);
        Assert.Equal(1 + accepted.Count(a => a == "add"), storedQuantity);
        var storedStatus = await StoredAsync<string>(orderId, "status");
        Assert.Equal(accepted.Contains("pay") ? "Paid" : "Open", storedStatus);
        var isPaidAtSet = await StoredAsync<bool>(orderId, "paid_at IS NOT NULL");
        Assert.Equal(accepted.Contains("pay"), isPaidAtSet);
    }

    private Task<string> StoredItemQuantitiesAsync(Guid orderId) => StoredAsync<string>(orderId, ItemQuantitiesSql);

    private async Task<List<Guid>> AddDistinctLinesAsync(Guid orderId, int count)
    {
        var itemIds = new List<Guid>();
        for (var i = 0; i < count; i++)
        {
            var menuItemId = await _client.CreateMenuItemAsync($"Side {i}", 1.25m);
            var response = await _client.AddItemAsync(orderId, menuItemId, 1);
            await response.AssertSuccessAsync();
            var order = await response.ReadDataAsync();
            itemIds.Add(order.GetProperty("items").EnumerateArray()
                .Single(l => l.GetProperty("menuItemId").GetGuid() == menuItemId).GetProperty("id").GetGuid());
        }

        return itemIds;
    }

    private Task<string> StoredItemIdsAsync(Guid orderId) => StoredAsync<string>(orderId, ItemIdsSql);

    private Task<HttpResponseMessage> SendChangeAsync(string change, Guid orderId) => change switch
    {
        "apply-discount" => _client.ApplyDiscountAsync(orderId, new { rate = 10 }),
        "remove-discount" => _client.RemoveDiscountAsync(orderId),
        "set-tip" => _client.SetTipAsync(orderId, 18m),
        "remove-tip" => _client.RemoveTipAsync(orderId),
        _ => _client.SetPaymentMethodAsync(orderId, "Card"),
    };

    private async Task<(Guid OrderId, Guid MenuItemId)> OrderWithOneItemAsync()
    {
        var menuItemId = await _client.CreateMenuItemAsync("Bun cha", 9.50m);
        var orderId = await _client.CreateOrderAsync();
        var addItemResponse = await _client.AddItemAsync(orderId, menuItemId, 1);
        await addItemResponse.AssertSuccessAsync();
        return (orderId, menuItemId);
    }

    /// <summary>Returns the label of every accepted request.</summary>
    private static List<string> AssertOnlyOkOrConflict(IReadOnlyList<(ErrorCode? Status, string Label)> results)
    {
        var unexpected = results
            .Where(r => r.Status is not (null or ErrorCode.ConcurrentChange or ErrorCode.DataConflict))
            .GroupBy(r => r.Status)
            .Select(g => $"{g.Key} x{g.Count()}")
            .ToList();
        Assert.True(unexpected.Count == 0, $"Expected only success or a conflict, got: {string.Join(", ", unexpected)}");

        var accepted = results.Where(r => r.Status is null).Select(r => r.Label).ToList();
        Assert.NotEmpty(accepted);
        return accepted;
    }

    /// <summary>
    /// For races where a request can legitimately find the order already closed. Returns the label of every accepted
    /// request.
    /// </summary>
    private static List<string> AssertOnlySuccessConflictOrOrderNotOpen(
        IReadOnlyList<(ErrorCode? Status, string Label)> results)
    {
        var unexpected = results
            .Where(r => r.Status is not (null or ErrorCode.ConcurrentChange or ErrorCode.DataConflict or ErrorCode.OrderNotOpen))
            .GroupBy(r => r.Status)
            .Select(g => $"{g.Key} x{g.Count()}")
            .ToList();
        Assert.True(unexpected.Count == 0, $"Expected only success, a conflict or OrderNotOpen, got: {string.Join(", ", unexpected)}");

        var accepted = results.Where(r => r.Status is null).Select(r => r.Label).ToList();
        Assert.NotEmpty(accepted);
        return accepted;
    }

    /// <summary>Releases all requests at once so they hit the same order row together.</summary>
    private static async Task<IReadOnlyList<(ErrorCode?, string)>> ConcurrentlyAsync(
        IEnumerable<Func<Task<(ErrorCode?, string)>>> requests)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = requests
            .Select(async send =>
            {
                await start.Task;
                return await send();
            })
            .ToList();

        start.SetResult();
        return await Task.WhenAll(running);
    }

    /// <summary>Reads straight from Postgres so the API's own view can't hide a lost update.</summary>
    private async Task<T> StoredAsync<T>(Guid orderId, string expression)
    {
        string connectionString;
        using (var scope = factory.Services.CreateScope())
        {
            connectionString = scope.ServiceProvider.GetRequiredService<PosDbContext>().Database.GetConnectionString()!;
        }

        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        var orderValueSql = $"SELECT {expression} FROM orders o WHERE o.id = @o";
        await using var cmd = new NpgsqlCommand(orderValueSql, conn);
        cmd.Parameters.AddWithValue("o", orderId);
        var value = await cmd.ExecuteScalarAsync();
        return value is DBNull ? default! : (T)value!;
    }
}
