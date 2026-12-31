using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Items;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Infrastructure.Seeding;
using AsrsDemo.Infrastructure.Settings;
using AsrsDemo.Simulator;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AsrsDemo.Tests;

public sealed class SettingsServiceTests : IAsyncLifetime
{
    private TestDatabase _database = null!;
    private SettingsService _settings = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await TestDatabase.CreateSeededAsync();
        _settings = CreateService(_database);
    }

    public ValueTask DisposeAsync()
    {
        _database.Dispose();
        return ValueTask.CompletedTask;
    }

    internal static SettingsService CreateService(TestDatabase database, SimulationClock? clock = null) => new(
        database.ContextFactory,
        new DatabaseSeeder(
            database.ContextFactory, Options.Create(new WarehouseLayout()), Options.Create(new CraneSpec()),
            Options.Create(new DemoDataOptions()), NullLogger<DatabaseSeeder>.Instance),
        new SimulationTimeSaver(FixedClock.AtDemoStart, database.ContextFactory, NullLogger<SimulationTimeSaver>.Instance),
        clock ?? new SimulationClock(TimeProvider.System, NullLogger<SimulationClock>.Instance),
        NullLogger<SettingsService>.Instance);

    [Fact]
    public async Task Policy_is_saved_and_invalid_values_are_rejected()
    {
        await _settings.SavePolicyAsync(
            new PolicySettings { Putaway = PutawayPolicyType.AbcZone, Retrieval = RetrievalPolicyType.Fefo, TravelTimeWeight = 0.55, DualCommand = false, Relocation = true }, Ct);

        var policy = (await _settings.LoadAsync(Ct)).Policy;
        Assert.Equal(
            (PutawayPolicyType.AbcZone, RetrievalPolicyType.Fefo, 0.55), (policy.Putaway, policy.Retrieval, policy.TravelTimeWeight));
        Assert.Equal((false, true), (policy.DualCommand, policy.Relocation));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _settings.SavePolicyAsync(new PolicySettings { TravelTimeWeight = -1 }, Ct));
        Assert.Equal(0.55, (await _settings.LoadAsync(Ct)).Policy.TravelTimeWeight);
    }

    [Fact]
    public async Task Crane_spec_change_recalculates_zones_and_keeps_stock()
    {
        var before = Zones();

        // 승강이 아주 느려지면 낮은 층이 가까운 구역이 된다.
        await _settings.SaveCraneSpecAsync(new CraneSpec { LiftSpeedMetersPerMinute = 5 }, Ct);

        var after = Zones();
        Assert.NotEqual(before, after);
        Assert.Equal([120, 180, 300], after.Values.CountBy(z => z).OrderBy(p => p.Key).Select(p => p.Value));
        Assert.Equal(AbcClass.A, after["01-L-20-01-1"]);
        Assert.Equal(5, (await _settings.LoadAsync(Ct)).Crane.LiftSpeedMetersPerMinute);
        await using var db = _database.Open();
        Assert.Equal(360, db.Pallets.Count());
    }

    [Fact]
    public async Task Layout_change_resets_data_but_keeps_crane_and_policy_settings()
    {
        await _settings.SavePolicyAsync(new PolicySettings { Putaway = PutawayPolicyType.Nearest }, Ct);
        await _settings.SaveCraneSpecAsync(new CraneSpec { TravelSpeedMetersPerMinute = 200 }, Ct);
        using (var fixture = await OrderFixture.CreateAsync())
        {
            // 참조 관계가 있는 데이터까지 모두 있는 상태에서 지운다.
            await fixture.Orders.RegisterAsync(Domain.Orders.OrderType.Inbound, 5, [new("ITM-A01", null, 3)], Ct);
            await fixture.PumpAsync();
            await CreateService(fixture.Database).ChangeLayoutAsync(new WarehouseLayout { Aisles = 2, Bays = 10 }, Ct);
            await using var other = fixture.Database.Open();
            Assert.Equal((0, 0, 0, 0), (other.WorkOrders.Count(), other.WorkTasks.Count(), other.WmsToWcsMessages.Count(), other.WcsToWmsMessages.Count()));
        }

        await _settings.ChangeLayoutAsync(new WarehouseLayout { Aisles = 2, Bays = 10 }, Ct);

        var all = await _settings.LoadAsync(Ct);
        Assert.Equal((2, 10, 200d, PutawayPolicyType.Nearest), (all.Layout.Aisles, all.Layout.Bays, all.Crane.TravelSpeedMetersPerMinute, all.Policy.Putaway));
        await using var db = _database.Open();
        Assert.Equal((200, 2, 120), (db.Locations.Count(), db.Cranes.Count(), db.Pallets.Count()));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _settings.ChangeLayoutAsync(new WarehouseLayout { Sides = 3 }, Ct));
    }

    [Fact]
    public async Task Data_reset_restores_the_first_data_and_keeps_the_settings()
    {
        using var fixture = await OrderFixture.CreateAsync();
        await fixture.Orders.RegisterAsync(Domain.Orders.OrderType.Inbound, 5, [new("ITM-A01", null, 3)], Ct);
        await fixture.PumpAsync();
        var clock = new SimulationClock(TimeProvider.System, NullLogger<SimulationClock>.Instance);
        var settings = CreateService(fixture.Database, clock);
        await settings.SavePolicyAsync(new PolicySettings { Relocation = true }, Ct);

        await settings.ResetDataAsync(Ct);

        await using var db = fixture.Database.Open();
        Assert.Equal((0, 0, 360, 600), (db.WorkOrders.Count(), db.WorkTasks.Count(), db.Pallets.Count(), db.Locations.Count()));
        Assert.True((await settings.LoadAsync(Ct)).Policy.Relocation);
        Assert.True(clock.IsPaused);
    }

    private Dictionary<string, AbcClass> Zones()
    {
        using var db = _database.Open();
        return db.Locations.ToDictionary(l => l.LocationCode, l => l.Zone);
    }
}
