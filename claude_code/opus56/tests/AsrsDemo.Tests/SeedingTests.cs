using System.Reflection;
using System.Text.Json;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Items;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AsrsDemo.Tests;

[Collection(TestDatabase.SequentialCollection)]
public sealed class SeedingTests : IDisposable
{
    private readonly TestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Fact]
    public void Same_seed_gives_identical_data_and_another_seed_does_not()
    {
        string Serialize(int seed) => JsonSerializer.Serialize(Generate(new(), new() { RandomSeed = seed }));

        Assert.Equal(Serialize(1), Serialize(1));
        Assert.NotEqual(Serialize(1), Serialize(2));
    }

    [Fact]
    public void Default_data_matches_the_specification()
    {
        var data = Generate(new(), new());

        Assert.Equal([6, 9, 15], data.Items.CountBy(i => i.AbcClass).OrderBy(p => p.Key).Select(p => p.Value));
        Assert.Equal(600, data.Locations.Count);
        Assert.Equal(360, data.Pallets.Count);
        Assert.Equal(3, data.Cranes.Count);
        Assert.Equal(data.Items.Count, data.Pallets.Select(p => p.ItemCode).Distinct().Count());
        Assert.All(
            data.Locations.Where(l => l.Status == LocationStatus.Occupied).CountBy(l => l.Aisle),
            aisle => Assert.Equal(120, aisle.Value));
    }

    [Fact]
    public void Zones_split_each_aisle_20_30_50_by_travel_time()
    {
        var travel = new TravelTimeCalculator(new(), new());

        foreach (var aisle in Generate(new(), new()).Locations.GroupBy(l => l.Aisle))
        {
            var zones = aisle.GroupBy(l => l.Zone).OrderBy(z => z.Key)
                .Select(z => z.Select(l => travel.GetTravelSeconds(CranePosition.Station, new(l.Bay, l.Level))).ToList())
                .ToList();

            Assert.Equal([40, 60, 100], zones.Select(z => z.Count));
            Assert.True(zones[0].Max() <= zones[1].Min());
            Assert.True(zones[1].Max() <= zones[2].Min());
        }
    }

    [Theory]
    [InlineData(3, 1, 20, 10, 3, 0.6)]
    [InlineData(2, 2, 15, 8, 3, 0.95)]
    [InlineData(1, 1, 3, 2, 1, 1.0)]
    [InlineData(1, 1, 10, 4, 0, 0.8)]
    [InlineData(1, 1, 5, 2, 3, 0)]
    public void Stock_is_consistent_for_any_layout(int aisles, int sides, int bays, int levels, int highLevels, double fillRate)
    {
        var layout = new WarehouseLayout { Aisles = aisles, Sides = sides, Bays = bays, Levels = levels, HighLevelCount = highLevels };
        var options = new DemoDataOptions { FillRate = fillRate };

        var data = Generate(layout, options);

        var items = data.Items.ToDictionary(i => i.ItemCode);
        var cells = data.Locations.ToDictionary(l => l.LocationCode);
        Assert.Equal(layout.TotalCells, cells.Count);
        Assert.Equal((int)Math.Round(layout.TotalCells * fillRate), data.Pallets.Count);
        Assert.Equal(data.Pallets.Count, data.Transactions.Count);
        Assert.Equal(
            data.Locations.Where(l => l.Status == LocationStatus.Occupied).Select(l => l.LocationCode).Order(),
            data.Pallets.Select(p => p.LocationCode!).Order());
        Assert.All(data.Pallets, p =>
        {
            Assert.True(cells[p.LocationCode!].Fits(p.Weight, items[p.ItemCode].HeightClass));
            Assert.True(p.InboundAt < options.BaseTime.UtcDateTime);
            Assert.True(p.ExpireDate is null || p.ExpireDate > options.BaseTime.UtcDateTime);
        });
    }

    [Fact]
    public void Impossible_layout_reports_a_clear_error() =>
        Assert.Throws<InvalidOperationException>(() => Generate(new() { CellMaxWeightKg = 1 }, new()));

    [Fact]
    public async Task Seeding_twice_changes_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = _database.BuildServices();
        var seeder = services.GetRequiredService<DatabaseSeeder>();

        Assert.True(await seeder.SeedIfEmptyAsync(ct));
        Assert.False(await seeder.SeedIfEmptyAsync(ct));

        await using var db = _database.Open();
        Assert.Equal(600, await db.Locations.CountAsync(ct));
        Assert.Equal(360, await db.Pallets.CountAsync(ct));
        Assert.Equal(360, await db.StockTransactions.CountAsync(ct));
    }

    [Fact]
    public async Task Every_layout_crane_and_policy_setting_is_stored()
    {
        await _database.SeedAsync();
        using var db = _database.Open();
        var stored = db.SystemSettings.Select(s => s.Key).ToList();

        var expected = Keys<WarehouseLayout>("Warehouse").Concat(Keys<CraneSpec>("Crane"))
            .Concat(Keys<PolicySettings>("Policy")).Append("Simulation:CurrentTimeUtc");

        Assert.Equal(expected.Order(), stored.Order());
    }

    private static IEnumerable<string> Keys<T>(string section) =>
        typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.SetMethod is not null)
            .Select(p => $"{section}:{p.Name}");

    private static DemoData Generate(WarehouseLayout layout, DemoDataOptions options) =>
        DemoDataGenerator.Generate(layout, new CraneSpec(), options);
}
