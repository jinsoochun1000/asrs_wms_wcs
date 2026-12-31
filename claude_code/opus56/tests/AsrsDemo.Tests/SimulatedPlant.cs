using AsrsDemo.App.Services;
using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Contracts.Stations;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Infrastructure.Settings;
using AsrsDemo.Simulator;
using AsrsDemo.Wcs;
using AsrsDemo.Wcs.Alarms;
using AsrsDemo.Wcs.Operations;
using AsrsDemo.Wcs.Tasks;
using AsrsDemo.Wms;
using AsrsDemo.Wms.Orders;
using AsrsDemo.Wms.Racks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AsrsDemo.Tests;

/// <summary>화면을 뺀 WMS·WCS·시뮬레이터 전체. 시계는 테스트가 직접 진행시킨다.</summary>
internal sealed class SimulatedPlant : IAsyncDisposable
{
    private readonly ServiceProvider _services;
    private readonly List<IHostedService> _hosted;

    private SimulatedPlant(TestDatabase database, ServiceProvider services)
    {
        Database = database;
        _services = services;
        // 실제 시간으로 시계를 돌리는 서비스만 뺀다.
        _hosted = [.. services.GetServices<IHostedService>().Where(s => s is not BackgroundService)];
    }

    public TestDatabase Database { get; }

    public SimulationClock Clock => _services.GetRequiredService<SimulationClock>();

    public OrderService Orders => _services.GetRequiredService<OrderService>();

    public VirtualWarehouse Warehouse => _services.GetRequiredService<VirtualWarehouse>();

    public IStationDriver Stations => _services.GetRequiredService<IStationDriver>();

    public VirtualCrane Crane(int no) =>
        (VirtualCrane)_services.GetRequiredService<IReadOnlyList<ICraneDriver>>().Single(c => c.CraneNo == no);

    public ICraneOperations Operations => _services.GetRequiredService<ICraneOperations>();

    public TaskQueueService Queue => _services.GetRequiredService<TaskQueueService>();

    public AlarmService Alarms => _services.GetRequiredService<AlarmService>();

    public IFaultInjector Faults => _services.GetRequiredService<IFaultInjector>();

    public RackService Racks => _services.GetRequiredService<RackService>();

    public IReadOnlyList<ICraneDriver> Drivers => _services.GetRequiredService<IReadOnlyList<ICraneDriver>>();

    public T Get<T>() where T : notnull => _services.GetRequiredService<T>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>프로그램을 시작한 것과 같다. 같은 DB로 다시 부르면 재시작이 된다.</summary>
    public static async Task<SimulatedPlant> StartAsync(TestDatabase database, TimeProvider? realTime = null)
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddOptions()
            .AddSingleton(database.ContextFactory)
            .AddInterfaceServices()
            .AddAsrsSimulator()
            .AddAsrsWcs()
            .AddAsrsWms()
            .AddSingleton<SimulationInitializer>()
            .AddSingleton<ScenarioRunner>()
            // 따로 주지 않으면 실제 시간을 멈춰, PC가 바쁠 때 시뮬레이션 시각이 밀리지 않게 한다.
            .AddSingleton(realTime ?? new ManualTimeProvider());

        var plant = new SimulatedPlant(database, services.BuildServiceProvider());
        await plant._services.GetRequiredService<SimulationInitializer>().InitializeAsync(Ct);
        foreach (var service in plant._hosted)
        {
            await service.StartAsync(Ct);
        }

        return plant;
    }

    public Task RunAsync(TimeSpan time) => Clock.AdvanceToAsync(Clock.UtcNow + time);

    /// <summary>작업자의 조작처럼 시계가 흘러야 끝나는 일을 실행한다.</summary>
    public async Task<T> OperateAsync<T>(Func<Task<T>> operation)
    {
        var running = operation();
        while (!running.IsCompleted)
        {
            await RunAsync(TimeSpan.FromMilliseconds(100));
            // 끝난 결과가 전달되는 동안 시뮬레이션 시간이 필요 이상으로 흐르지 않게 한다.
            await Task.WhenAny(running, Task.Delay(10, Ct));
        }

        return await running;
    }

    public Task OperateAsync(Func<Task> operation) => OperateAsync(async () =>
    {
        await operation();
        return true;
    });

    /// <summary>조건이 맞을 때까지 시뮬레이션 시간을 1초씩 진행한다.</summary>
    public async Task RunUntilAsync(Func<AsrsDbContext, bool> condition, TimeSpan limit)
    {
        var deadline = Clock.UtcNow + limit;
        while (!Query(condition))
        {
            Assert.True(Clock.UtcNow < deadline, $"시뮬레이션 {limit} 안에 끝나지 않았습니다.");
            await RunAsync(TimeSpan.FromSeconds(1));
        }
    }

    public T Query<T>(Func<AsrsDbContext, T> query)
    {
        using var db = Database.Open();
        return query(db);
    }

    /// <summary>장부(DB)의 셀과 재고가 가상 창고의 실물과 같은지 확인한다.</summary>
    /// <param name="except">이중입고·공출고로 실물이 장부와 다른 셀.</param>
    public void AssertLedgerMatchesReality(params string[] except)
    {
        var cells = Query(db => db.Locations.Where(l => !except.Contains(l.LocationCode)).ToList());
        var pallets = Query(db => db.Pallets.Where(p => p.LocationCode != null && !except.Contains(p.LocationCode)).ToDictionary(p => p.LocationCode!, p => p.Lpn));
        Assert.Equal(cells.Count(c => c.Status is LocationStatus.Occupied or LocationStatus.OutReserved), pallets.Count);
        Assert.All(cells, c => Assert.Equal(
            Warehouse.GetCell(new(c.Aisle, c.Side, c.Bay, c.Level))?.Lpn, pallets.GetValueOrDefault(c.LocationCode)));
    }

    public async Task ChangePolicyAsync(PolicySettings policy)
    {
        await using var db = Database.Open();
        await db.UpsertSettingsAsync(SettingRows.From(policy), Ct);
        await db.SaveChangesAsync(Ct);
    }

    /// <summary>시각을 저장하고 멈춘다. 진행 중이던 작업은 그대로 둔다.</summary>
    public async ValueTask DisposeAsync()
    {
        foreach (var service in _hosted.AsEnumerable().Reverse())
        {
            await service.StopAsync(CancellationToken.None);
        }

        await using (var db = Database.Open())
        {
            await db.SaveSimulationTimeAsync(Clock.UtcNow, CancellationToken.None);
        }

        await _services.DisposeAsync();
    }
}
