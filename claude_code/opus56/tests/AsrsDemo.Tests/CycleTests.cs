using AsrsDemo.App.Services;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Items;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Wcs.Dispatching;
using AsrsDemo.Wms.Orders;

namespace AsrsDemo.Tests;

/// <summary>복합 동작의 묶는 규칙(6.3).</summary>
public sealed class CycleDispatcherTests
{
    private static readonly DateTime Now = FixedClock.AtDemoStart.UtcNow;

    private readonly CycleDispatcher _dispatcher =
        new(new PriorityDispatchPolicy(), new TravelTimeCalculator(new CraneSpec(), new WarehouseLayout()));

    [Fact]
    public void Pairs_the_inbound_with_the_closest_outbound()
    {
        var plan = Plan([Out("O1", "01-L-19-09-1"), Out("O2", "01-R-11-05-1"), Out("O3", "01-L-02-01-1"), In("I1", "01-L-10-05-1")]);

        Assert.Equal(("I1", "O2", false), (plan!.Task.TaskNo, plan.NextTaskNo, plan.CompletesPair));
    }

    [Fact]
    public void Runs_single_tasks_when_pairing_is_off_or_one_side_is_missing()
    {
        Assert.Null(Plan([In("I1", "01-L-10-05-1"), Out("O1", "01-L-10-06-1")], isPairing: false)!.NextTaskNo);
        Assert.Null(Plan([In("I1", "01-L-10-05-1")])!.NextTaskNo);
        Assert.Null(Plan([Out("O1", "01-L-10-06-1")])!.NextTaskNo);
        Assert.Null(Plan([]));
    }

    [Fact]
    public void Urgent_outbound_does_not_wait_for_a_pair()
    {
        var plan = Plan([In("I1", "01-L-10-05-1"), Out("O1", "01-L-10-06-1"), Out("O9", "01-L-19-09-1", 9)]);
        Assert.Equal(("O9", null), (plan!.Task.TaskNo, plan.NextTaskNo));

        // 입고도 긴급이고 먼저 왔으면, 가까운 일반 출고가 아니라 긴급 출고를 뒤에 붙인다.
        plan = Plan([In("I9", "01-L-10-05-1", 9, 1), Out("O1", "01-L-10-06-1"), Out("O9", "01-L-19-09-1", 9)]);
        Assert.Equal(("I9", "O9"), (plan!.Task.TaskNo, plan.NextTaskNo));
    }

    [Fact]
    public void Urgent_task_that_arrives_during_a_cycle_goes_before_the_paired_outbound()
    {
        var pair = new TaskPair("I1", "O1");
        var paired = Out("O1", "01-L-10-06-1");

        Assert.True(Plan([paired, Out("O2", "01-L-01-01-1", 8)], pair)!.CompletesPair);
        Assert.Equal(("O9", false), Describe(Plan([paired, Out("O9", "01-L-19-09-1", 9)], pair)));
        // 묶어 둔 출고가 취소됐으면 새로 고른다.
        Assert.Equal(("O2", false), Describe(Plan([Out("O2", "01-L-01-01-1")], pair)));

        static (string, bool) Describe(DispatchPlan? plan) => (plan!.Task.TaskNo, plan.CompletesPair);
    }

    [Fact]
    public void Far_outbound_with_higher_priority_is_not_passed_over()
    {
        var inbound = In("I1", "01-L-10-05-1");
        Assert.Equal("FAR", Plan([inbound, Out("NEAR", "01-L-10-06-1", 5), Out("FAR", "01-L-19-09-1", 7)])!.NextTaskNo);
        // 10분 기다린 작업은 우선순위가 2만큼 높은 것과 같다.
        Assert.Equal("FAR", Plan([inbound, Out("NEAR", "01-L-10-06-1", 5), Out("FAR", "01-L-19-09-1", 5, 10)])!.NextTaskNo);
    }

    [Fact]
    public void Relocation_is_not_started_while_any_order_task_waits()
    {
        var relocation = new WorkTask("R1", WorkTaskType.Relocation, null, null, "P", "01-L-19-09-1", "01-L-01-01-1", 1, 1, Now);

        Assert.Equal("R1", Plan([relocation])!.Task.TaskNo);
        // 출고 버퍼가 차서 지금 시작하지 못하는 출고도 기다리는 작업이다.
        Assert.Null(_dispatcher.Plan([relocation, Out("O1", "01-L-01-01-1")], t => t.TaskNo != "O1", null, true, Now));
    }

    private DispatchPlan? Plan(IReadOnlyList<WorkTask> tasks, TaskPair? pair = null, bool isPairing = true) =>
        _dispatcher.Plan(tasks, _ => true, pair, isPairing, Now);

    private static WorkTask In(string no, string cell, int priority = 5, int waitedMinutes = 0) =>
        new(no, WorkTaskType.Inbound, "ORD", 1, "P" + no, "IN-01", cell, 1, priority, Now.AddMinutes(-waitedMinutes));

    private static WorkTask Out(string no, string cell, int priority = 5, int waitedMinutes = 0) =>
        new(no, WorkTaskType.Outbound, "ORD", 1, "P" + no, cell, "OUT-01", 1, priority, Now.AddMinutes(-waitedMinutes));
}

/// <summary>복합 동작과 재배치를 화면을 뺀 전체 구성으로 확인한다.</summary>
public sealed class CycleTests : IAsyncLifetime
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(5);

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
    public async Task Inbound_and_outbound_run_as_one_cycle_and_save_time()
    {
        var paired = await RunMixedOrdersAsync(_plant);

        var tasks = _plant.Query(db => db.WorkTasks.ToList());
        var outbounds = tasks.Where(t => t is { TaskType: WorkTaskType.Outbound, PairTaskNo: not null }).ToList();
        Assert.NotEmpty(outbounds);
        Assert.All(outbounds, o =>
        {
            var inbound = tasks.Single(t => t.TaskNo == o.PairTaskNo);
            Assert.Equal((WorkTaskType.Inbound, o.TaskNo, o.CraneNo), (inbound.TaskType, inbound.PairTaskNo, inbound.CraneNo));
            Assert.True(inbound.CompletedAt <= o.StartedAt);
            Assert.DoesNotContain(tasks, t => t.CraneNo == o.CraneNo && t.StartedAt > inbound.StartedAt && t.StartedAt < o.StartedAt);
        });
        _plant.AssertLedgerMatchesReality();

        using var database = await TestDatabase.CreateSeededAsync();
        await using var single = await SimulatedPlant.StartAsync(database);
        await single.ChangePolicyAsync(new PolicySettings { DualCommand = false });
        var separate = await RunMixedOrdersAsync(single);
        Assert.False(single.Query(db => db.WorkTasks.Any(t => t.PairTaskNo != null)));
        Assert.True(paired < separate, $"복합 {paired}, 단일 {separate}");
    }

    [Fact]
    public async Task Relocation_moves_a_class_stock_into_the_near_zone()
    {
        await _plant.RunAsync(TimeSpan.FromMinutes(1));
        Assert.False(_plant.Query(db => db.WorkTasks.Any()));
        var inboundAt = _plant.Query(db => db.Pallets.ToDictionary(p => p.Lpn, p => p.InboundAt));
        await _plant.ChangePolicyAsync(new PolicySettings { Relocation = true });

        await _plant.RunUntilAsync(db => db.WorkTasks.Count(t => t.Status == WorkTaskStatus.Completed) >= 4, Hour);
        await _plant.RunAsync(Settle);

        await using var db = _database.Open();
        var cells = db.Locations.ToDictionary(l => l.LocationCode);
        Assert.All(db.WorkTasks.Where(t => t.Status == WorkTaskStatus.Completed).ToList(), t =>
        {
            Assert.Equal((WorkTaskType.Relocation, cells[t.FromPos].Aisle), (t.TaskType, cells[t.ToPos].Aisle));
            Assert.NotEqual(AbcClass.A, cells[t.FromPos].Zone);
            Assert.Equal(AbcClass.A, cells[t.ToPos].Zone);
            var pallet = db.Pallets.Single(p => p.Lpn == t.Lpn);
            Assert.Equal((t.ToPos, inboundAt[t.Lpn]), (pallet.LocationCode, pallet.InboundAt));
            Assert.Equal(AbcClass.A, db.Items.Single(i => i.ItemCode == pallet.ItemCode).AbcClass);
        });
        Assert.Equal(360, db.Pallets.Count(p => p.PositionType == PalletPositionType.Rack || p.PositionType == PalletPositionType.Crane));
    }

    [Fact]
    public async Task No_new_relocation_starts_while_orders_wait()
    {
        await _plant.ChangePolicyAsync(new PolicySettings { Relocation = true });
        await _plant.RunUntilAsync(db => db.WorkTasks.Any(t => t.Status == WorkTaskStatus.Executing), Hour);
        var registeredAt = _plant.Clock.UtcNow;
        var order = await _plant.Orders.RegisterAsync(OrderType.Outbound, 1, [new OrderLineInput("ITM-A01", null, 6)], Ct);

        await _plant.RunUntilAsync(db => db.WorkOrders.Single(o => o.OrderNo == order.OrderNo).Status == OrderStatus.Completed, Hour);
        await _plant.RunAsync(TimeSpan.FromMinutes(3));

        var tasks = _plant.Query(db => db.WorkTasks.ToList());
        foreach (var crane in tasks.Where(t => t.TaskType == WorkTaskType.Outbound).GroupBy(t => t.CraneNo))
        {
            // WCS가 오더를 받기까지 1초 안에 시작한 재배치는 제외한다.
            Assert.DoesNotContain(tasks, t => t.TaskType == WorkTaskType.Relocation && t.CraneNo == crane.Key
                && t.StartedAt > registeredAt.AddSeconds(2) && t.StartedAt < crane.Max(o => o.StartedAt));
        }

        // 오더가 끝나면 다시 한다.
        Assert.Contains(tasks, t => t.TaskType == WorkTaskType.Relocation && t.StartedAt > tasks.Where(o => o.TaskType == WorkTaskType.Outbound).Min(o => o.CompletedAt));
    }

    private static async Task<TimeSpan> RunMixedOrdersAsync(SimulatedPlant plant)
    {
        var from = plant.Clock.UtcNow;
        await plant.Orders.RegisterAsync(OrderType.Inbound, 5, [new OrderLineInput("ITM-A01", null, 9)], Ct);
        await plant.Orders.RegisterAsync(OrderType.Outbound, 5, [new OrderLineInput("ITM-A02", null, 9)], Ct);
        await plant.RunUntilAsync(db => db.WorkOrders.All(o => o.Status == OrderStatus.Completed), Hour);
        var elapsed = plant.Clock.UtcNow - from;
        await plant.RunAsync(Settle);
        return elapsed;
    }
}
