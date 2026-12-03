using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Pos.Domain.Common;
using Pos.Infrastructure.Persistence;

namespace Pos.Api.IntegrationTests;

/// <summary>
/// Hidden verifier from Day 3, adapted to the Day 6 API (menu items created via the API, table <c>order_menu_items</c>).
/// Two terminals (or a double-tap) adding to the same order at the same time.
/// The invariant, whatever the fix (retry or conflict): no 5xx, every rejected request
/// is a conflict, and the stored quantity equals exactly the number of accepted requests.
/// </summary>
public class ConcurrentAddItemTests(PosApiFactory factory) : IClassFixture<PosApiFactory>
{
    private const int ConcurrentRequests = 20;

    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Concurrent_adds_of_an_existing_item_do_not_lose_quantity()
    {
        var cappuccino = await _client.CreateMenuItemAsync("Cappuccino", 4.50m);
        var orderId = await _client.CreateOrderAsync();
        var addItemResponse = await _client.AddItemAsync(orderId, cappuccino, 1);
        await addItemResponse.AssertSuccessAsync();

        var statuses = await AddItemConcurrentlyAsync(orderId, cappuccino);

        AssertNoServerErrorsAndOnlyConflicts(statuses);
        var accepted = statuses.Count(s => s is null);
        var storedCappuccinoQuantity = await StoredQuantityAsync(orderId, cappuccino);
        Assert.Equal(1 + accepted, storedCappuccinoQuantity);
    }

    [Fact]
    public async Task Concurrent_first_adds_of_a_new_item_never_return_500()
    {
        var espresso = await _client.CreateMenuItemAsync("Espresso", 3.00m);
        var orderId = await _client.CreateOrderAsync();

        var statuses = await AddItemConcurrentlyAsync(orderId, espresso);

        AssertNoServerErrorsAndOnlyConflicts(statuses);
        var accepted = statuses.Count(s => s is null);
        Assert.True(accepted >= 1, "At least one of the concurrent adds must succeed.");
        var storedEspressoQuantity = await StoredQuantityAsync(orderId, espresso);
        Assert.Equal(accepted, storedEspressoQuantity);
    }

    private static void AssertNoServerErrorsAndOnlyConflicts(IReadOnlyList<ErrorCode?> statuses)
    {
        var unexpected = statuses
            .Where(s => s is not (null or ErrorCode.ConcurrentChange or ErrorCode.DataConflict))
            .GroupBy(s => s)
            .Select(g => $"{g.Key} x{g.Count()}")
            .ToList();
        Assert.True(unexpected.Count == 0, $"Expected only success or a conflict, got: {string.Join(", ", unexpected)}");
    }

    /// <summary>Releases all requests at once so they hit the same order row together.</summary>
    private async Task<IReadOnlyList<ErrorCode?>> AddItemConcurrentlyAsync(Guid orderId, Guid menuItemId)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = Enumerable.Range(0, ConcurrentRequests)
            .Select(async _ =>
            {
                await start.Task;
                using var response = await _client.AddItemAsync(orderId, menuItemId, 1);
                return await response.OutcomeAsync();
            })
            .ToList();

        start.SetResult();
        return await Task.WhenAll(requests);
    }

    /// <summary>Reads straight from Postgres so the API's own view can't hide a lost update.</summary>
    private async Task<int> StoredQuantityAsync(Guid orderId, Guid menuItemId)
    {
        string connectionString;
        using (var scope = factory.Services.CreateScope())
        {
            connectionString = scope.ServiceProvider.GetRequiredService<PosDbContext>().Database.GetConnectionString()!;
        }

        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        const string menuItemQuantitySql =
            "SELECT COALESCE(SUM(quantity), 0)::int FROM order_menu_items WHERE order_id = @o AND menu_item_id = @m";
        await using var cmd = new NpgsqlCommand(menuItemQuantitySql, conn);
        cmd.Parameters.AddWithValue("o", orderId);
        cmd.Parameters.AddWithValue("m", menuItemId);
        var storedQuantity = await cmd.ExecuteScalarAsync();
        return (int)storedQuantity!;
    }
}
