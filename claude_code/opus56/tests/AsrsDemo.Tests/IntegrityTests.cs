using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Wms.Demo;
using AsrsDemo.Wms.Integrity;
using AsrsDemo.Wms.Orders;
using Microsoft.EntityFrameworkCore;

namespace AsrsDemo.Tests;

/// <summary>14장의 통합 점검.</summary>
public sealed class IntegrityTests : IAsyncLifetime
{
    private TestDatabase _database = null!;
    private SimulatedPlant _plant = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await TestDatabase.CreateSeededAsync();
        _plant = await SimulatedPlant.StartAsync(_database);
    }

    public async ValueTask DisposeAsync()
    {
        await _plant.DisposeAsync();
        _database.Dispose();
    }

    [Fact]
    public async Task Ledger_is_consistent_after_500_automatic_orders()
    {
        var generator = _plant.Get<AutoOrderGenerator>();
        generator.Start(new AutoOrderSettings(300, 0.5, AbcRatio.Default));
        while (generator.Status.Registered < 500)
        {
            Assert.True(generator.Status.Skipped < 100, $"건너뜀 {generator.Status.Skipped}건");
            await _plant.RunAsync(TimeSpan.FromSeconds(10));
            if (generator.Status.Registered % 100 < 1)
            {
                // 작업이 진행 중일 때도 항상 맞아야 한다.
                await AssertPassedAsync();
            }
        }

        generator.Stop();
        while (_plant.Query(db => db.WorkTasks.Any(t => t.Status != WorkTaskStatus.Completed && t.Status != WorkTaskStatus.Cancelled)))
        {
            await _plant.RunAsync(TimeSpan.FromSeconds(30));
        }

        await _plant.RunAsync(TimeSpan.FromSeconds(5));
        await AssertPassedAsync();
        _plant.AssertLedgerMatchesReality();
        Assert.True(_plant.Query(db => db.WorkOrders.Count(o => o.Status == OrderStatus.Completed)) >= 500);
        Assert.False(_plant.Query(db => db.Locations.Any(l => l.Status == LocationStatus.InReserved || l.Status == LocationStatus.OutReserved)));
        Assert.False(_plant.Query(db => db.Alarms.Any()));
    }

    [Fact]
    public async Task Work_in_progress_is_counted_separately()
    {
        await _plant.Orders.RegisterAsync(OrderType.Inbound, 5, [new OrderLineInput("ITM-A01", null, 6)], Ct);
        await _plant.Orders.RegisterAsync(OrderType.Outbound, 5, [new OrderLineInput("ITM-A02", null, 6)], Ct);
        var hasStockOnCrane = false;
        for (var i = 0; i < 120; i++)
        {
            await _plant.RunAsync(TimeSpan.FromSeconds(1));
            await AssertPassedAsync();
            hasStockOnCrane |= _plant.Query(db => db.Pallets.Any(p => p.PositionType == PalletPositionType.Crane && p.InboundAt != null));
        }

        Assert.True(hasStockOnCrane);
    }

    [Theory]
    [InlineData("UPDATE Location SET Status = 'Occupied' WHERE LocationCode = (SELECT LocationCode FROM Location WHERE Status = 'Empty' LIMIT 1)", 0)]
    [InlineData("UPDATE Location SET Status = 'InReserved' WHERE LocationCode = (SELECT LocationCode FROM Location WHERE Status = 'Empty' LIMIT 1)", 1)]
    [InlineData("DELETE FROM StockTransaction WHERE TxNo = 1", 2)]
    public async Task Broken_ledger_is_reported(string damage, int failedIndex)
    {
        await using (var db = _database.Open())
        {
            await db.Database.ExecuteSqlRawAsync(damage, Ct);
        }

        var checks = await _plant.Get<IntegrityService>().CheckAsync(Ct);

        Assert.Equal([failedIndex], checks.Index().Where(c => !c.Item.IsPassed).Select(c => c.Index));
    }

    private async Task AssertPassedAsync() =>
        Assert.All(await _plant.Get<IntegrityService>().CheckAsync(Ct), c => Assert.True(c.IsPassed, $"{c.Name}: {c.Detail}"));
}
