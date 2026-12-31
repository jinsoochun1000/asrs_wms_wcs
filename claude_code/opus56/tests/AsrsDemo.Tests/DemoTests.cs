using AsrsDemo.App.Services;
using AsrsDemo.App.ViewModels;
using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Items;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Wcs.Operations;
using AsrsDemo.Wms.Dashboard;
using AsrsDemo.Wms.Demo;
using AsrsDemo.Wms.Integrity;
using AsrsDemo.Wms.Orders;
using Microsoft.Extensions.Logging.Abstractions;
using Wpf.Ui.Controls;

namespace AsrsDemo.Tests;

/// <summary>데모 기능 테스트의 공통 준비.</summary>
public abstract class DemoTestBase : IAsyncLifetime
{
    private static readonly TimeSpan Limit = TimeSpan.FromHours(2);
    private protected static readonly TimeSpan Settle = TimeSpan.FromSeconds(5);

    private protected TestDatabase _database = null!;
    private protected SimulatedPlant _plant = null!;

    private protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    private protected ScenarioRunner Runner => _plant.Get<ScenarioRunner>();

    private protected AutoOrderGenerator Generator => _plant.Get<AutoOrderGenerator>();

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

    private protected int Executing() => _plant.Query(db => db.WorkTasks.Count(t => t.Status == WorkTaskStatus.Executing));

    private protected Task StartAsync(string code) => Runner.StartAsync(ScenarioRunner.Scenarios.Single(s => s.Code == code), Ct);

    private protected Task RunUntilFinishedAsync() => _plant.RunUntilAsync(_ => !Runner.Current!.IsRunning, Limit);

    private protected async Task FinishAsync()
    {
        await _plant.RunUntilAsync(db => db.WorkTasks.All(t => t.Status == WorkTaskStatus.Completed || t.Status == WorkTaskStatus.Cancelled), Limit);
        await _plant.RunAsync(Settle);
    }
}

/// <summary>시나리오 S1~S5.</summary>
public sealed class ScenarioTests : DemoTestBase
{
    [Fact]
    public async Task S1_basic_orders_are_completed_and_shown_on_the_dashboard()
    {
        var before = await _plant.Get<DashboardService>().GetAsync(Ct);
        Assert.Equal((600, 360, 0.6, 0, 0), (before.TotalCells, before.LoadedCells, before.FillRate, before.Inbound, before.Outbound));

        await StartAsync("S1");
        await FinishAsync();

        var after = await _plant.Get<DashboardService>().GetAsync(Ct);
        Assert.Equal((3, 3, 360, 0, 0), (after.Inbound, after.Outbound, after.LoadedCells, after.WaitingTasks, after.ExecutingTasks));
        Assert.Equal((24, 3, 3), (after.Hourly.Count, after.Hourly[9].Inbound, after.Hourly[9].Outbound));
        Assert.Equal(_plant.Query(db => db.WorkTasks.Count(t => t.TaskType == WorkTaskType.Outbound && t.PairTaskNo != null)), after.DualCycles);
        Assert.Equal(new OrderProgress(6, 6, 6), await _plant.Orders.GetProgressAsync(Runner.Current!.OrderNos, Ct));
        _plant.AssertLedgerMatchesReality();
    }

    [Fact]
    public async Task S2_peak_is_spread_over_the_aisles_and_uses_dual_cycles()
    {
        await StartAsync("S2");
        Assert.Equal(60, Runner.Current!.OrderNos.Count);
        await _plant.RunAsync(Settle);
        Assert.Equal(60, (await _plant.Get<DashboardService>().GetAsync(Ct)).Aisles.Sum(a => a.WaitingTasks) + Executing());
        await FinishAsync();

        var tasks = _plant.Query(db => db.WorkTasks.ToList());
        Assert.Equal(60, tasks.Count);
        Assert.All(tasks.CountBy(t => t.CraneNo), c => Assert.InRange(c.Value, 10, 30));
        Assert.Equal(3, tasks.Select(t => t.CraneNo).Distinct().Count());
        Assert.True(tasks.Count(t => t.PairTaskNo != null) >= 20);
        _plant.AssertLedgerMatchesReality();
    }

    [Fact]
    public async Task S3_double_storage_is_reassigned_and_completed()
    {
        await StartAsync("S3");
        await FinishAsync();

        Assert.Equal(CraneAlarmCodes.DoubleStorage, _plant.Query(db => db.Alarms.Single().Code));
        Assert.Equal(3, _plant.Query(db => db.StockTransactions.Count(t => t.TxType == StockTransactionType.Inbound)));
        _plant.AssertLedgerMatchesReality(_plant.Query(db => db.Locations.Single(l => l.BlockReason != null && l.BlockReason.StartsWith("E101")).LocationCode));
    }

    [Fact]
    public async Task S4_fault_sends_new_work_to_the_other_aisles_and_the_crane_recovers()
    {
        await StartAsync("S4");
        Assert.True(Runner.Current!.IsRunning);
        Assert.Contains("아직 진행 중", (await Assert.ThrowsAsync<BusinessRuleException>(() => StartAsync("S1"))).Message);
        await RunUntilFinishedAsync();
        var faultAt = _plant.Query(db => db.Alarms.Single()).OccurredAt;
        await _plant.RunAsync(TimeSpan.FromMinutes(5));

        var tasks = _plant.Query(db => db.WorkTasks.ToList());
        var added = tasks.Where(t => t.CreatedAt >= faultAt).ToList();
        Assert.NotEmpty(added);
        Assert.DoesNotContain(added, t => t.CraneNo == 2);
        var stopped = Assert.Single(tasks, t => t.Status == WorkTaskStatus.Error);
        Assert.Equal(2, stopped.CraneNo);

        await _plant.Alarms.AcknowledgeAsync(_plant.Query(db => db.Alarms.Single().Id), Ct);
        await _plant.OperateAsync(() => _plant.Operations.ResetAsync(2));
        await _plant.RunAsync(TimeSpan.FromMinutes(1));
        await _plant.OperateAsync(() => _plant.Operations.RecoverTaskAsync(2, stopped.TaskNo, TaskRecovery.Resume));
        await FinishAsync();
        _plant.AssertLedgerMatchesReality();
    }

    [Fact]
    public async Task S5_urgent_outbound_overtakes_the_waiting_ones()
    {
        await StartAsync("S5");
        await RunUntilFinishedAsync();
        await FinishAsync();

        var tasks = _plant.Query(db => db.WorkTasks.ToList());
        var urgent = Assert.Single(tasks, t => t.Priority == 9);
        Assert.True(tasks.Where(t => t.CraneNo == urgent.CraneNo && t.CreatedAt < urgent.CreatedAt).Count(t => t.StartedAt > urgent.StartedAt) >= 1);
        // 투입한 뒤 같은 크레인에서 먼저 시작한 작업이 없다.
        Assert.DoesNotContain(tasks, t => t.CraneNo == urgent.CraneNo && t.StartedAt > urgent.CreatedAt.AddSeconds(2) && t.StartedAt < urgent.StartedAt);
    }
}

/// <summary>시나리오를 거부하는 조건, 자동 오더, 데모 제어와 대시보드 화면.</summary>
public sealed class DemoTests : DemoTestBase
{
    [Fact]
    public async Task Scenario_is_refused_while_paused_or_when_the_crane_is_manual()
    {
        _plant.Clock.Pause();
        Assert.Contains("일시정지", (await Assert.ThrowsAsync<BusinessRuleException>(() => StartAsync("S1"))).Message);
        _plant.Clock.Resume();
        await _plant.OperateAsync(() => _plant.Operations.ChangeModeAsync(2, CraneMode.Manual));
        Assert.Contains("2호기", (await Assert.ThrowsAsync<BusinessRuleException>(() => StartAsync("S4"))).Message);
        foreach (var no in new[] { 1, 3 })
        {
            await _plant.OperateAsync(() => _plant.Operations.ChangeModeAsync(no, CraneMode.Manual));
        }

        Assert.Contains("가동 중인 크레인이 없습니다", (await Assert.ThrowsAsync<BusinessRuleException>(() => StartAsync("S1"))).Message);
        Assert.Null(Runner.Current);
        Assert.False(_plant.Query(db => db.WorkOrders.Any()));
    }

    [Fact]
    public async Task Scenario_is_refused_while_every_crane_has_a_stopped_task()
    {
        await StartAsync("S2");
        await _plant.RunAsync(TimeSpan.FromSeconds(20));
        await _plant.DisposeAsync();
        _plant = await SimulatedPlant.StartAsync(_database);
        await _plant.RunAsync(Settle);

        Assert.Contains("멈춘 작업", (await Assert.ThrowsAsync<BusinessRuleException>(() => StartAsync("S4"))).Message);
        Assert.Equal(60, _plant.Query(db => db.WorkOrders.Count()));
    }

    [Fact]
    public async Task Auto_orders_follow_the_rate_and_the_ratios_until_stopped()
    {
        Generator.Start(new AutoOrderSettings(120, 0.75, new AbcRatio(0, 100, 0)));
        await _plant.RunAsync(TimeSpan.FromMinutes(30));

        var status = Generator.Status;
        Assert.InRange(status.Registered + status.Skipped, 40, 80);
        await using (var db = _database.Open())
        {
            var orders = db.WorkOrders.Select(o => new { o.OrderNo, o.OrderType, Item = o.Lines.First().ItemCode }).ToList();
            Assert.Equal(status.Registered, orders.Count);
            Assert.InRange((double)orders.Count(o => o.OrderType == OrderType.Inbound) / orders.Count, 0.6, 0.9);
            var classes = db.Items.ToDictionary(i => i.ItemCode, i => i.AbcClass);
            Assert.All(orders, o => Assert.Equal(AbcClass.B, classes[o.Item]));
            Assert.Equal(orders.Max(o => o.OrderNo[^4..]), status.LastOrderNo![^4..]);
        }

        Generator.Stop();
        await _plant.RunAsync(TimeSpan.FromMinutes(5));
        Assert.Equal(status with { IsRunning = false }, Generator.Status);
        Assert.Equal(status.Registered, _plant.Query(db => db.WorkOrders.Count()));
    }

    [Fact]
    public async Task Auto_orders_skip_when_there_is_no_stock_to_ship()
    {
        await using (var db = _database.Open())
        {
            foreach (var pallet in db.Pallets.ToList())
            {
                pallet.SetHold(true);
            }

            await db.SaveChangesAsync(Ct);
        }

        Generator.Start(new AutoOrderSettings(600, 0, AbcRatio.Default));
        await _plant.RunAsync(TimeSpan.FromMinutes(2));

        Assert.Equal((0, true), (Generator.Status.Registered, Generator.Status.Skipped > 5));
        Assert.False(_plant.Query(db => db.WorkOrders.Any(o => o.Status != OrderStatus.Cancelled)));
    }

    [Fact]
    public async Task Demo_screen_runs_scenarios_controls_auto_orders_and_resets()
    {
        var (dialogs, restarter) = (new FakeDialogs(), new FakeRestarter());
        var vm = new DemoControlViewModel(
            Runner, Generator, _plant.Orders, SettingsServiceTests.CreateService(_database, _plant.Clock), _plant.Get<IntegrityService>(),
            new FaultInjectionViewModel(_plant.Faults, _plant.Drivers), dialogs, restarter, NullLogger<DemoControlViewModel>.Instance);
        await vm.ActivateAsync();
        Assert.Equal(("중지됨", false), (vm.AutoOrderText, vm.StopAutoOrdersCommand.CanExecute(null)));

        await vm.RunScenarioCommand.ExecuteAsync(ScenarioRunner.Scenarios[0]);
        Assert.Equal(("S1 기본 입출고", "오더 6건 · 파렛트 0/6 완료"), (vm.ScenarioTitle, vm.ScenarioProgress));
        Assert.Single(vm.ScenarioLog);

        vm.OrdersPerHourText = "많이";
        await vm.StartAutoOrdersCommand.ExecuteAsync(null);
        Assert.Equal((InfoBarSeverity.Warning, false), (vm.NoticeSeverity, vm.IsGenerating));
        (vm.OrdersPerHourText, vm.InboundPercentText) = ("60", "150");
        await vm.StartAutoOrdersCommand.ExecuteAsync(null);
        Assert.Contains("입고 비율", vm.Notice);
        vm.InboundPercentText = "50";
        await vm.StartAutoOrdersCommand.ExecuteAsync(null);
        Assert.True(vm.IsGenerating);
        await vm.StopAutoOrdersCommand.ExecuteAsync(null);
        Assert.False(vm.IsGenerating);

        await vm.CheckIntegrityCommand.ExecuteAsync(null);
        Assert.Equal((4, InfoBarSeverity.Success), (vm.IntegrityChecks.Count(c => c.IsPassed), vm.NoticeSeverity));

        await vm.ResetDataCommand.ExecuteAsync(null);
        Assert.Equal((0, 6), (restarter.Count, _plant.Query(db => db.WorkOrders.Count())));
        dialogs.Answer = true;
        await vm.ResetDataCommand.ExecuteAsync(null);
        Assert.Equal((1, 0), (restarter.Count, _plant.Query(db => db.WorkOrders.Count())));
    }

    [Fact]
    public async Task Dashboard_screen_keeps_the_chart_data_until_it_changes()
    {
        var vm = new DashboardViewModel(
            _plant.Get<DashboardService>(), _plant.Alarms, _plant.Operations, _plant.Drivers, NullLogger<DashboardViewModel>.Instance);
        await vm.ActivateAsync();
        var hourly = vm.Hourly;
        await vm.RefreshAsync();
        Assert.Same(hourly, vm.Hourly);
        Assert.Equal((3, 0), (vm.Aisles.Count, vm.Alarms!.Unacknowledged));

        await StartAsync("S3");
        await FinishAsync();
        await vm.RefreshAsync();
        Assert.Equal((3, 3d), (vm.Data!.RecentKpi.Completed, vm.Data.RecentKpi.PalletsPerHour));
        Assert.InRange(vm.Utilization, 0.1, 1);
        Assert.True(vm.Data.RecentKpi.TravelDistanceMeters > 0);
        Assert.Equal((3, 1), (vm.Hourly.Sum(h => h.Inbound), vm.Alarms.Unacknowledged));
    }

    private sealed class FakeDialogs : IDialogService
    {
        public bool Answer { get; set; }

        public bool Confirm(string message) => Answer;

        public string? ShowSaveCsv(string defaultFileName) => null;
    }

    private sealed class FakeRestarter : IApplicationRestarter
    {
        public int Count { get; private set; }

        public void Restart() => Count++;
    }
}
