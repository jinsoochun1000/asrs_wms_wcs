using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Wcs.Dispatching;
using AsrsDemo.Wms.Orders;

namespace AsrsDemo.Tests;

/// <summary>오더 등록부터 크레인 동작, 재고 반영, 반출까지 끝에서 끝까지 확인한다.</summary>
public sealed class WcsEngineTests : IAsyncLifetime
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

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
    public async Task Inbound_order_runs_to_stock()
    {
        var order = await RegisterAsync(OrderType.Inbound, 3);

        await _plant.RunUntilAsync(db => IsCompleted(db, order), Hour);

        var tasks = (await _plant.Orders.GetDetailAsync(order, Ct)).Tasks;
        Assert.All(tasks, t =>
        {
            Assert.Equal(WorkTaskStatus.Completed, t.Status);
            // 재고 시각은 메시지 처리 시각이 아니라 하역을 마친 시각이다.
            Assert.Equal(t.CompletedAt, t.InboundAt);
            Assert.True(t.StartedAt < t.CompletedAt);
        });
        Assert.Equal(363, StockCount());
        _plant.AssertLedgerMatchesReality();
        Assert.Equal(3, _plant.Query(db => db.Cranes.Sum(c => c.TotalCycles)));
        Assert.True(_plant.Query(db => db.Cranes.Sum(c => c.TotalDistance)) > 0);
        Assert.All(_plant.Query(db => db.Cranes.ToList()), c => Assert.Equal((null, null, CraneState.Idle), (c.CurrentTaskNo, c.LoadedLpn, c.State)));
    }

    [Fact]
    public async Task Outbound_order_is_shipped_by_the_forklift()
    {
        var order = await RegisterAsync(OrderType.Outbound, 1);

        await _plant.RunUntilAsync(db => IsCompleted(db, order), Hour);
        var task = Assert.Single((await _plant.Orders.GetDetailAsync(order, Ct)).Tasks);
        Assert.Equal((359, PalletPositionType.OutboundStation), (StockCount(), Position(task.Lpn)));
        Assert.Equal([task.Lpn], _plant.Stations.GetOutbound(task.CraneNo));

        // 반출은 출고대에 놓인 시점부터 20초 뒤다. 하역 시점은 포크 후진이 끝나기 3초 전이다.
        await _plant.RunUntilAsync(db => db.Pallets.Any(p => p.Lpn == task.Lpn && p.PositionType == PalletPositionType.Shipped), TimeSpan.FromSeconds(20));
        Assert.Empty(_plant.Stations.GetOutbound(task.CraneNo));
        _plant.AssertLedgerMatchesReality();
        Assert.Equal(
            ["TaskAccepted", "TaskStarted", "PickedUp", "TaskCompleted", "PalletShipped"],
            _plant.Query(db => db.WcsToWmsMessages.OrderBy(m => m.Seq).AsEnumerable().Select(m => m.MessageType.ToString()).ToList()));
    }

    [Fact]
    public async Task Mixed_orders_leave_no_reservation_and_a_consistent_ledger()
    {
        var codes = _plant.Query(db => db.Items.Select(i => i.ItemCode).Order().Take(10).ToList());
        var requested = 0;
        foreach (var (index, code) in codes.Index())
        {
            var result = await _plant.Orders.RegisterAsync(
                index % 2 == 0 ? OrderType.Inbound : OrderType.Outbound, (index % 9) + 1, [new(code, null, 4)], Ct);
            requested += result.AllocatedQty;
        }

        await _plant.RunUntilAsync(db => db.WorkTasks.All(t => t.Status == WorkTaskStatus.Completed), Hour);
        await _plant.RunAsync(TimeSpan.FromMinutes(2));

        var (inbound, outbound) = _plant.Query(db => (
            db.StockTransactions.Count(t => t.TxType == StockTransactionType.Inbound),
            db.StockTransactions.Count(t => t.TxType == StockTransactionType.Outbound)));
        Assert.Equal(requested, inbound + outbound);
        Assert.Equal(360 + inbound - outbound, StockCount());
        Assert.Equal(0, _plant.Query(db => db.Locations.Count(l => l.Status == LocationStatus.InReserved || l.Status == LocationStatus.OutReserved)));
        Assert.Equal(outbound, _plant.Query(db => db.Pallets.Count(p => p.PositionType == PalletPositionType.Shipped)));
        Assert.DoesNotContain(_plant.Query(db => db.WcsToWmsMessages.ToList()), m => m.Status != InterfaceMessageStatus.Processed);
        _plant.AssertLedgerMatchesReality();
    }

    [Fact]
    public async Task Outbound_waits_while_the_station_is_full_but_inbound_goes_on()
    {
        // 크레인 한 대로는 지게차보다 빨리 채우기 어려우므로 버퍼를 미리 채워 둔다.
        for (var i = 0; i < 3; i++)
        {
            Assert.True(_plant.Warehouse.TryPutOutbound(1, new Simulator.Cargo($"X{i}", 1)));
        }

        var outbound = await RegisterAsync(OrderType.Outbound, 17);
        var firstOutbound = (await _plant.Orders.GetDetailAsync(outbound, Ct)).Tasks.First(t => t.CraneNo == 1);
        await _plant.RunAsync(TimeSpan.FromSeconds(15));

        Assert.Equal(CraneState.Idle, _plant.Crane(1).GetStatus().State);
        Assert.DoesNotContain(_plant.Query(db => db.WorkTasks.Where(t => t.CraneNo == 1).ToList()), t => t.Status != WorkTaskStatus.Queued);
        Assert.NotEqual(CraneState.Idle, _plant.Crane(2).GetStatus().State);

        await _plant.RunAsync(TimeSpan.FromSeconds(10));
        Assert.Contains(_plant.Query(db => db.WorkTasks.Where(t => t.CraneNo == firstOutbound.CraneNo).ToList()), t => t.Status == WorkTaskStatus.Executing);
    }

    [Fact]
    public async Task Inbound_station_is_filled_up_to_its_capacity_and_cancelled_pallets_leave()
    {
        await _plant.ChangePolicyAsync(new PolicySettings { Putaway = PutawayPolicyType.Nearest });
        var order = await RegisterAsync(OrderType.Inbound, 30);
        await _plant.RunAsync(TimeSpan.FromSeconds(3));
        var busiest = (await _plant.Orders.GetDetailAsync(order, Ct)).Tasks.GroupBy(t => t.CraneNo).MaxBy(g => g.Count())!;
        Assert.True(busiest.Count() > 4);
        Assert.Equal(3, _plant.Stations.GetInbound(busiest.Key).Count);
        var last = _plant.Stations.GetInbound(busiest.Key)[^1];
        Assert.Equal(PalletPositionType.InboundStation, Position(last));

        await _plant.Orders.CancelTaskAsync(busiest.Single(t => t.Lpn == last).TaskNo, Ct);
        await _plant.RunAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(PalletPositionType.Returned, Position(last));
        Assert.DoesNotContain(last, _plant.Stations.GetInbound(busiest.Key));
        await _plant.Orders.CancelOrderAsync(order, Ct);
        await _plant.RunUntilAsync(db => db.WorkOrders.Single(o => o.OrderNo == order).Status == OrderStatus.Cancelled, Hour);
        await _plant.RunAsync(TimeSpan.FromSeconds(2));
        Assert.All(Enumerable.Range(1, 3), aisle => Assert.Empty(_plant.Stations.GetInbound(aisle)));
        _plant.AssertLedgerMatchesReality();
    }

    [Fact]
    public async Task Urgent_order_overtakes_waiting_tasks()
    {
        await RegisterAsync(OrderType.Outbound, 9);
        await _plant.RunAsync(TimeSpan.FromSeconds(5));
        var urgent = await _plant.Orders.RegisterAsync(OrderType.Outbound, 9, [new("ITM-A01", null, 1)], Ct);
        await _plant.RunUntilAsync(db => IsCompleted(db, urgent.OrderNo), Hour);

        var task = Assert.Single((await _plant.Orders.GetDetailAsync(urgent.OrderNo, Ct)).Tasks);
        var sameCrane = _plant.Query(db => db.WorkTasks.Where(t => t.CraneNo == task.CraneNo && t.TaskNo != task.TaskNo).ToList());
        // 이미 실행 중이던 작업 하나만 앞선다.
        Assert.Single(sameCrane, t => t.StartedAt < task.StartedAt);
        Assert.Contains(sameCrane, t => t.StartedAt is null || t.StartedAt > task.StartedAt);
    }

    [Fact]
    public void Waiting_raises_the_effective_priority()
    {
        var start = FixedClock.AtDemoStart.UtcNow;
        var (old, recent) = (Task("T-1", 5, start), Task("T-2", 6, start.AddMinutes(5)));
        var policy = new PriorityDispatchPolicy();

        Assert.Equal(6, PriorityDispatchPolicy.GetEffectivePriority(old, start.AddMinutes(5)), 9);
        // 5분을 기다린 5는 방금 온 6과 같아지고, 같으면 먼저 온 작업부터 한다.
        Assert.Equal("T-1", policy.Select([recent, old], start.AddMinutes(5))!.TaskNo);
        Assert.Equal("T-3", policy.Select([recent, old, Task("T-3", 7, start.AddMinutes(5))], start.AddMinutes(5))!.TaskNo);
        Assert.Null(policy.Select([], start));
    }

    [Theory]
    [InlineData(IdlePositionType.Stay)]
    [InlineData(IdlePositionType.Station)]
    [InlineData(IdlePositionType.Center)]
    public async Task Idle_crane_waits_at_the_chosen_position(IdlePositionType idle)
    {
        await _plant.ChangePolicyAsync(new PolicySettings { IdlePosition = idle });
        var order = await RegisterAsync(OrderType.Inbound, 1);
        await _plant.RunUntilAsync(db => IsCompleted(db, order), Hour);
        await _plant.RunAsync(TimeSpan.FromMinutes(1));

        var task = Assert.Single((await _plant.Orders.GetDetailAsync(order, Ct)).Tasks);
        var cell = _plant.Query(db => db.Locations.Single(l => l.LocationCode == task.ToPos));
        var expected = idle switch
        {
            IdlePositionType.Station => CranePosition.Station,
            IdlePositionType.Center => new CranePosition(10, 5),
            _ => new CranePosition(cell.Bay, cell.Level),
        };
        Assert.Equal((CraneState.Idle, expected), (_plant.Crane(task.CraneNo).GetStatus().State, _plant.Crane(task.CraneNo).GetStatus().Position));
    }

    [Fact]
    public async Task Failed_task_stops_only_its_own_crane()
    {
        var order = await RegisterAsync(OrderType.Outbound, 9);
        _plant.Crane(1).FailNextForkOperation();
        var tasks = (await _plant.Orders.GetDetailAsync(order, Ct)).Tasks;
        Assert.True(tasks.Count(t => t.CraneNo == 1) > 1);

        await _plant.RunUntilAsync(db => db.WorkTasks.Any(t => t.Status == WorkTaskStatus.Error), Hour);
        await _plant.RunUntilAsync(db => db.WorkTasks.Count(t => t.Status == WorkTaskStatus.Completed) == 8, Hour);

        // 시작하지 않은 작업은 다른 동의 재고로 옮겨 끝내고, 실패한 작업만 고장 난 크레인에 남는다.
        var failed = _plant.Query(db => db.WorkTasks.Single(t => t.Status == WorkTaskStatus.Error));
        Assert.Equal(1, failed.CraneNo);
        var message = _plant.Query(db => db.WcsToWmsMessages.Single(m => m.MessageType == InterfaceMessageType.TaskFailed));
        Assert.Contains(CraneAlarmCodes.ForkTimeout, message.Payload);
        // 멈춘 크레인에는 새로 할당하지 않는다.
        var next = await RegisterAsync(OrderType.Inbound, 6);
        Assert.All((await _plant.Orders.GetDetailAsync(next, Ct)).Tasks, t => Assert.NotEqual(1, t.CraneNo));
    }

    [Fact]
    public async Task Restart_keeps_waiting_work_but_does_not_resume_the_interrupted_crane()
    {
        var order = await RegisterAsync(OrderType.Outbound, 9);
        await _plant.RunUntilAsync(db => db.Pallets.Any(p => p.PositionType == PalletPositionType.OutboundStation), Hour);
        var executing = _plant.Query(db => db.WorkTasks.Where(t => t.Status == WorkTaskStatus.Executing).ToList());
        Assert.NotEmpty(executing);
        var waiting = _plant.Query(db => db.Pallets.Where(p => p.PositionType == PalletPositionType.OutboundStation).Select(p => p.Lpn).ToList());

        await _plant.DisposeAsync();
        _plant = await SimulatedPlant.StartAsync(_database);
        var free = Enumerable.Range(1, 3).Except(executing.Select(t => t.CraneNo)).ToList();
        await _plant.RunAsync(TimeSpan.FromMinutes(10));

        Assert.All(executing, t => Assert.Equal(WorkTaskStatus.Error, _plant.Query(db => db.WorkTasks.Single(x => x.TaskNo == t.TaskNo).Status)));
        // 다시 시작한 뒤에도 출고대 반출은 이어지고, 멈춘 크레인의 대기 작업은 그대로 남는다.
        Assert.All(waiting, lpn => Assert.Equal(PalletPositionType.Shipped, Position(lpn)));
        var tasks = (await _plant.Orders.GetDetailAsync(order, Ct)).Tasks;
        Assert.All(tasks.Where(t => free.Contains(t.CraneNo)), t => Assert.Equal(WorkTaskStatus.Completed, t.Status));
        Assert.All(executing, t => Assert.Equal(CraneState.Idle, _plant.Crane(t.CraneNo).GetStatus().State));
    }

    [Fact]
    public async Task Restart_while_idle_continues_normally()
    {
        var first = await RegisterAsync(OrderType.Inbound, 2);
        await _plant.RunUntilAsync(db => IsCompleted(db, first), Hour);
        var before = Enumerable.Range(1, 3).Select(no => _plant.Crane(no).GetStatus().Position).ToList();

        await _plant.DisposeAsync();
        _plant = await SimulatedPlant.StartAsync(_database);
        Assert.Equal(before, Enumerable.Range(1, 3).Select(no => _plant.Crane(no).GetStatus().Position));
        _plant.AssertLedgerMatchesReality();

        var second = await RegisterAsync(OrderType.Outbound, 3);
        await _plant.RunUntilAsync(db => IsCompleted(db, second), Hour);
        _plant.AssertLedgerMatchesReality();
    }

    [Fact]
    public async Task Old_crane_history_is_deleted_after_30_days()
    {
        var now = _plant.Clock.UtcNow;
        await using (var db = _database.Open())
        {
            db.Add(new CraneEventLog(1, CraneState.Idle, 0, 1, null, now.AddDays(-31)));
            db.Add(new CraneEventLog(1, CraneState.Idle, 0, 1, null, now.AddDays(-29)));
            await db.SaveChangesAsync(Ct);
        }

        await _plant.RunAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(now.AddDays(-29), Assert.Single(_plant.Query(db => db.CraneEventLogs.ToList())).OccurredAt);
    }

    private async Task<string> RegisterAsync(OrderType type, int qty)
    {
        var result = await _plant.Orders.RegisterAsync(type, 5, [new OrderLineInput("ITM-A01", null, qty)], Ct);
        Assert.Equal(0, result.ShortageQty);
        return result.OrderNo;
    }

    private static WorkTask Task(string no, int priority, DateTime createdAt) =>
        new(no, WorkTaskType.Relocation, null, null, "P1", "A", "B", 1, priority, createdAt);

    private static bool IsCompleted(AsrsDbContext db, string orderNo) =>
        db.WorkOrders.Single(o => o.OrderNo == orderNo).Status == OrderStatus.Completed;

    private int StockCount() => _plant.Query(db => db.Pallets.Count(p => p.PositionType == PalletPositionType.Rack));

    private PalletPositionType Position(string lpn) => _plant.Query(db => db.Pallets.Single(p => p.Lpn == lpn).PositionType);
}

/// <summary>배속이 달라도 전체 흐름의 시뮬레이션 시각이 같은지 확인한다.</summary>
public sealed class EngineSpeedTests
{
    [Fact]
    public async Task Speed_does_not_change_any_task_time()
    {
        var runs = await Task.WhenAll(RunAsync(1), RunAsync(20));

        Assert.Equal(6, runs[0].Count);
        Assert.Equal(runs[0], runs[1]);
    }

    private static async Task<List<(string, DateTime?, DateTime?)>> RunAsync(int speed)
    {
        using var database = await TestDatabase.CreateSeededAsync();
        var real = new ManualTimeProvider();
        await using var plant = await SimulatedPlant.StartAsync(database, real);
        await plant.Orders.RegisterAsync(OrderType.Inbound, 5, [new("ITM-A01", null, 3)], TestContext.Current.CancellationToken);
        await plant.Orders.RegisterAsync(OrderType.Outbound, 5, [new("ITM-A02", null, 3)], TestContext.Current.CancellationToken);
        plant.Clock.SetSpeed(speed);
        for (var elapsed = 0; elapsed < 300; elapsed += speed)
        {
            real.Advance(TimeSpan.FromSeconds(1));
            await plant.Clock.TickAsync();
        }

        var tasks = plant.Query(db => db.WorkTasks.OrderBy(t => t.TaskNo).ToList());
        Assert.All(tasks, t => Assert.Equal(WorkTaskStatus.Completed, t.Status));
        return tasks.ConvertAll(t => (t.TaskNo, t.StartedAt, t.CompletedAt));
    }
}
