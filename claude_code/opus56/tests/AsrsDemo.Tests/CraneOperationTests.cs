using AsrsDemo.App.Controls;
using AsrsDemo.App.Services;
using AsrsDemo.App.ViewModels;
using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Wms.Orders;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging.Abstractions;
using Wpf.Ui.Controls;

namespace AsrsDemo.Tests;

/// <summary>크레인 모니터링, 작업 큐, 수동 조작.</summary>
public sealed class CraneOperationTests : IAsyncLifetime
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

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
    public async Task Manual_relocation_keeps_the_ledger_and_leaves_a_history()
    {
        var (from, to) = (Cell(LocationStatus.Occupied), Cell(LocationStatus.Empty));
        var lpn = _plant.Query(db => db.Pallets.Single(p => p.LocationCode == from.LocationCode).Lpn);
        Assert.True(await ChangeModeAsync(CraneMode.Manual));

        await MoveAsync(from);
        await HandleAsync(CraneCommandType.Load, from.Side);
        Assert.Equal((lpn, lpn), (_plant.Crane(1).GetStatus().LoadedLpn, _plant.Query(db => db.Cranes.Single(c => c.CraneNo == 1).LoadedLpn)));
        Assert.Equal(PalletPositionType.Crane, _plant.Query(db => db.Pallets.Single(p => p.Lpn == lpn).PositionType));
        Assert.Contains(lpn, await RejectAsync(() => _plant.Operations.ChangeModeAsync(1, CraneMode.Auto)));

        // 화물을 실은 채 프로그램을 다시 시작해도 이어서 내릴 수 있다.
        await _plant.DisposeAsync();
        _plant = await SimulatedPlant.StartAsync(_database);
        Assert.Equal((CraneMode.Manual, lpn), (_plant.Crane(1).GetStatus().Mode, _plant.Crane(1).GetStatus().LoadedLpn));

        await MoveAsync(to);
        await HandleAsync(CraneCommandType.Unload, to.Side);

        Assert.EndsWith("완료", _plant.Operations.GetActivity(1).LastManualResult);
        Assert.Equal(to.LocationCode, _plant.Query(db => db.Pallets.Single(p => p.Lpn == lpn).LocationCode));
        var history = _plant.Query(db => db.StockTransactions.Single(t => t.TxType == StockTransactionType.Relocation));
        Assert.Equal((lpn, from.LocationCode, to.LocationCode), (history.Lpn, history.FromPos, history.ToPos));
        Assert.Equal(360, _plant.Query(db => db.Pallets.Count(p => p.PositionType == PalletPositionType.Rack)));
        _plant.AssertLedgerMatchesReality();
        Assert.True(await ChangeModeAsync(CraneMode.Auto));
    }

    [Fact]
    public async Task Busy_crane_finishes_its_task_before_turning_manual()
    {
        await RegisterAsync(OrderType.Outbound, 9);
        await _plant.RunUntilAsync(db => db.WorkTasks.Any(t => t.CraneNo == 1 && t.Status == WorkTaskStatus.Executing), Minute);
        var running = _plant.Operations.GetActivity(1).TaskNo;

        Assert.False(await ChangeModeAsync(CraneMode.Manual));
        Assert.True(_plant.Operations.GetActivity(1).IsManualPending);
        await _plant.RunUntilAsync(_ => _plant.Crane(1).GetStatus().Mode == CraneMode.Manual, Hour);
        await _plant.RunAsync(Minute);

        Assert.Equal(WorkTaskStatus.Completed, Task(running!).Status);
        var others = _plant.Query(db => db.WorkTasks.Where(t => t.CraneNo == 1 && t.TaskNo != running).ToList());
        Assert.NotEmpty(others);
        Assert.All(others, t => Assert.Equal(WorkTaskStatus.Queued, t.Status));
        Assert.False(_plant.Operations.GetActivity(1).IsManualPending);

        Assert.True(await ChangeModeAsync(CraneMode.Auto));
        await _plant.RunUntilAsync(db => db.WorkTasks.All(t => t.Status == WorkTaskStatus.Completed), Hour);
        await _plant.RunAsync(TimeSpan.FromSeconds(5));
        _plant.AssertLedgerMatchesReality();
    }

    [Fact]
    public async Task Pending_manual_request_can_be_withdrawn()
    {
        await RegisterAsync(OrderType.Outbound, 9);
        await _plant.RunUntilAsync(db => db.WorkTasks.Any(t => t.CraneNo == 1 && t.Status == WorkTaskStatus.Executing), Minute);
        await ChangeModeAsync(CraneMode.Manual);

        await ChangeModeAsync(CraneMode.Auto);
        await _plant.RunUntilAsync(db => db.WorkTasks.All(t => t.Status == WorkTaskStatus.Completed), Hour);

        Assert.Equal(CraneMode.Auto, _plant.Crane(1).GetStatus().Mode);
    }

    [Fact]
    public async Task Unsafe_manual_operations_are_rejected_with_a_reason()
    {
        Assert.Contains("수동 모드", await RejectAsync(() => _plant.Operations.MoveManuallyAsync(1, 1, 1)));
        await ChangeModeAsync(CraneMode.Manual);
        Assert.Contains("없는 위치", await RejectAsync(() => _plant.Operations.MoveManuallyAsync(1, 99, 1)));
        Assert.Contains("입출고대", await RejectAsync(() => _plant.Operations.HandleCargoManuallyAsync(1, CraneCommandType.Load, RackSide.Left)));

        var empty = Cell(LocationStatus.Empty);
        await _plant.OperateAsync(() => _plant.Operations.MoveManuallyAsync(1, empty.Bay, empty.Level));
        Assert.Contains("맞춰 서 있지", await RejectAsync(() => _plant.Operations.HandleCargoManuallyAsync(1, CraneCommandType.Load, empty.Side)));
        await _plant.RunAsync(Minute);
        Assert.Contains("실을 화물이 없", await RejectAsync(() => _plant.Operations.HandleCargoManuallyAsync(1, CraneCommandType.Load, empty.Side)));
        await RejectAsync(() => _plant.Operations.HandleCargoManuallyAsync(1, CraneCommandType.Unload, empty.Side));

        var occupied = Cell(LocationStatus.Occupied);
        await MoveAsync(occupied);
        Assert.Contains("이미 화물", await RejectAsync(() => _plant.Operations.HandleCargoManuallyAsync(1, CraneCommandType.Unload, occupied.Side)));

        _plant.Clock.Pause();
        var paused = await Assert.ThrowsAsync<BusinessRuleException>(() => _plant.Operations.MoveManuallyAsync(1, 1, 1));
        Assert.Contains("일시정지", paused.Message);
        Assert.Empty(_plant.Query(db => db.WcsToWmsMessages.ToList()));
        _plant.AssertLedgerMatchesReality();
    }

    [Fact]
    public async Task Cells_reserved_by_tasks_cannot_be_touched_manually()
    {
        await RegisterAsync(OrderType.Outbound, 9);
        await RegisterAsync(OrderType.Inbound, 9);
        await ChangeModeAsync(CraneMode.Manual);
        await _plant.RunUntilAsync(_ => _plant.Crane(1).GetStatus().Mode == CraneMode.Manual, Hour);
        // 방금 끝난 작업이 장부에 반영되어 예약이 풀릴 때까지 기다린다.
        await _plant.RunAsync(TimeSpan.FromSeconds(5));
        var (outReserved, inReserved) = (Cell(LocationStatus.OutReserved), Cell(LocationStatus.InReserved));

        await MoveAsync(outReserved);
        Assert.Contains("예약", await RejectAsync(() => _plant.Operations.HandleCargoManuallyAsync(1, CraneCommandType.Load, outReserved.Side)));
        await MoveAsync(inReserved);
        Assert.Contains("예약", await RejectAsync(() => _plant.Operations.HandleCargoManuallyAsync(1, CraneCommandType.Unload, inReserved.Side)));
        // 수동 모드인 크레인에는 새 작업을 할당하지 않는다.
        var next = await RegisterAsync(OrderType.Inbound, 6);
        Assert.All((await _plant.Orders.GetDetailAsync(next, Ct)).Tasks, t => Assert.NotEqual(1, t.CraneNo));
    }

    [Fact]
    public async Task Operation_is_abandoned_only_if_it_has_not_started()
    {
        // 시계가 멈춰 있으면 시작하지 못한 채 포기하고, 나중에 시계가 흘러도 실행하지 않는다.
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => _plant.Operations.ChangeModeAsync(1, CraneMode.Manual));
        Assert.Contains("응답하지 않아", error.Message);
        await _plant.RunAsync(Minute);
        Assert.Equal(CraneMode.Auto, _plant.Crane(1).GetStatus().Mode);

        // 다른 연결이 DB를 6초 동안 잠가 늦어져도, 이미 시작한 조작은 실패로 알리지 않는다.
        await _plant.Operations.EmergencyStopAsync();
        await _plant.Operations.ReleaseEmergencyStopAsync();
        await _plant.Alarms.AcknowledgeAsync(_plant.Query(db => db.Alarms.Single().Id), Ct);
        await _plant.RunAsync(Minute);
        await using var blocker = _database.Open();
        await using var transaction = await blocker.Database.BeginTransactionAsync(Ct);
        var reset = _plant.Operations.ResetAsync(1);
        var running = System.Threading.Tasks.Task.Run(() => _plant.RunAsync(TimeSpan.FromMilliseconds(100)), Ct);
        await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(6), Ct);
        Assert.False(reset.IsCompleted);
        await transaction.RollbackAsync(Ct);
        await reset;
        await running;
        Assert.Equal(CraneState.Idle, _plant.Crane(1).GetStatus().State);
    }

    [Fact]
    public async Task Utilization_is_busy_time_over_online_time()
    {
        Assert.Equal(0, _plant.Operations.GetActivity(1).Utilization);
        var start = _plant.Clock.UtcNow;
        await ChangeModeAsync(CraneMode.Manual);
        await _plant.OperateAsync(() => _plant.Operations.MoveManuallyAsync(1, 20, 10));
        await _plant.RunAsync(Minute);

        var rate = _plant.Operations.GetActivity(1).Utilization;
        var total = (_plant.Clock.UtcNow - start).TotalSeconds;
        var busy = new TravelTimeCalculator(new CraneSpec(), new WarehouseLayout()).GetTravelSeconds(CranePosition.Station, new CranePosition(20, 10));
        Assert.Equal(busy, rate * total, 3);

        await _plant.Crane(1).ChangeModeAsync(CraneMode.Offline, Ct);
        await _plant.RunAsync(Hour);
        Assert.Equal(rate, _plant.Operations.GetActivity(1).Utilization, 6);
    }

    [Fact]
    public async Task Queue_lists_the_execution_order_and_priority_changes_it()
    {
        await RegisterAsync(OrderType.Outbound, 12);
        await _plant.RunUntilAsync(db => db.WorkTasks.Count(t => t.Status == WorkTaskStatus.Executing) == 3, Minute);
        var before = await _plant.Queue.GetActiveAsync(1, Ct);
        Assert.Equal(WorkTaskStatus.Executing, before[0].Status);
        Assert.True(before.Count > 3);
        Assert.Equal(12, (await _plant.Queue.GetActiveAsync(null, Ct)).Count);

        await _plant.Queue.ChangePriorityAsync(before[^1].TaskNo, 9, Ct);

        Assert.Equal(before[^1].TaskNo, (await _plant.Queue.GetActiveAsync(1, Ct))[1].TaskNo);
        await _plant.RunUntilAsync(_ => Task(before[0].TaskNo).Status == WorkTaskStatus.Completed, Hour);
        await _plant.RunAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(before[^1].TaskNo, _plant.Operations.GetActivity(1).TaskNo);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _plant.Queue.ChangePriorityAsync(before[^1].TaskNo, 1, Ct));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _plant.Queue.ChangePriorityAsync(before[1].TaskNo, 10, Ct));
    }

    [Fact]
    public async Task Cancelling_from_the_queue_releases_the_reservation()
    {
        var order = await RegisterAsync(OrderType.Outbound, 9);
        await _plant.RunUntilAsync(db => db.WorkTasks.Any(t => t.CraneNo == 1 && t.Status == WorkTaskStatus.Executing), Minute);
        var rows = await _plant.Queue.GetActiveAsync(1, Ct);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _plant.Queue.CancelAsync(rows[0].TaskNo, Ct));

        var last = rows[^1];
        await _plant.Queue.CancelAsync(last.TaskNo, Ct);
        await _plant.RunAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(WorkTaskStatus.Cancelled, Task(last.TaskNo).Status);
        Assert.Equal(LocationStatus.Occupied, _plant.Query(db => db.Locations.Single(l => l.LocationCode == last.FromPos).Status));
        Assert.Equal(8, _plant.Query(db => db.WorkOrders.Where(o => o.OrderNo == order).SelectMany(o => o.Lines).Sum(l => l.AllocatedQty)));
        Assert.DoesNotContain(await _plant.Queue.GetActiveAsync(1, Ct), t => t.TaskNo == last.TaskNo);
    }

    [Fact]
    public async Task Queue_screen_changes_and_cancels_only_waiting_tasks()
    {
        await RegisterAsync(OrderType.Outbound, 12);
        await _plant.RunUntilAsync(db => db.WorkTasks.Count(t => t.Status == WorkTaskStatus.Executing) == 3, Minute);
        var dialogs = new FakeDialogs();
        var vm = new TaskQueueViewModel(_plant.Queue, _plant.Drivers, dialogs, NullLogger<TaskQueueViewModel>.Instance);
        vm.SelectedCrane = vm.CraneOptions[1];
        await vm.ActivateAsync();
        Assert.All(vm.Tasks, t => Assert.Equal(1, t.CraneNo));

        vm.SelectedTask = vm.Tasks[0];
        Assert.False(vm.CancelCommand.CanExecute(null));
        vm.SelectedTask = vm.Tasks[^1];
        var taskNo = vm.SelectedTask.TaskNo;
        await vm.ChangePriorityCommand.ExecuteAsync(null);
        Assert.Equal((InfoBarSeverity.Success, taskNo, 9), (vm.NoticeSeverity, vm.SelectedTask?.TaskNo, vm.SelectedTask?.Priority));

        dialogs.Answer = false;
        await vm.CancelCommand.ExecuteAsync(null);
        Assert.Contains(vm.Tasks, t => t.TaskNo == taskNo);
        dialogs.Answer = true;
        await vm.CancelCommand.ExecuteAsync(null);
        Assert.DoesNotContain(vm.Tasks, t => t.TaskNo == taskNo);
    }

    [Fact]
    public async Task Manual_screen_enables_buttons_by_mode_and_shows_reasons()
    {
        var vm = new ManualControlViewModel(
            _plant.Drivers, _plant.Stations, _plant.Operations, _plant.Racks, NullLogger<ManualControlViewModel>.Instance);
        await vm.ActivateAsync();
        Assert.False(vm.MoveCommand.CanExecute(null) || vm.LoadCommand.CanExecute(RackSide.Left) || vm.SwitchToAutoCommand.CanExecute(null));

        await ExecuteAsync(vm.SwitchToManualCommand);
        Assert.True(vm.MoveCommand.CanExecute(null) && vm.SwitchToAutoCommand.CanExecute(null));
        Assert.False(vm.SwitchToManualCommand.CanExecute(null));

        vm.BayText = "셋";
        await ExecuteAsync(vm.MoveCommand);
        Assert.Equal(InfoBarSeverity.Warning, vm.NoticeSeverity);

        (vm.BayText, vm.LevelText) = ("3", "2");
        await ExecuteAsync(vm.MoveCommand);
        Assert.Equal(InfoBarSeverity.Success, vm.NoticeSeverity);
        await _plant.RunAsync(Minute);
        vm.RefreshStatus();
        Assert.Contains(vm.SelectedCrane.Details, d => d is { Label: "현재 위치", Value: "3칸 2층" });
        Assert.StartsWith("01-L-03-02-1", Assert.Single(vm.SelectedCrane.NearbyCells).Value);
        Assert.EndsWith("완료", vm.LastResult);

        vm.SelectedCrane = vm.Cranes[1];
        Assert.False(vm.MoveCommand.CanExecute(null));
    }

    [Fact]
    public async Task Monitor_shows_the_running_task_and_buffers()
    {
        await RegisterAsync(OrderType.Inbound, 9);
        await _plant.RunUntilAsync(db => db.Cranes.Any(c => c.CraneNo == 1 && c.LoadedLpn != null), Hour);
        var vm = new CraneMonitorViewModel(
            _plant.Drivers, _plant.Stations, _plant.Operations, _plant.Racks, NullLogger<CraneMonitorViewModel>.Instance);
        await vm.ActivateAsync();

        Assert.Equal(3, vm.Cranes.Count);
        var crane = vm.Cranes[0];
        var task = Task(_plant.Operations.GetActivity(1).TaskNo!);
        var details = crane.Details.ToDictionary(d => d.Label, d => d.Value);
        Assert.Equal((task.TaskNo, task.Lpn, $"셀 {task.ToPos}", "자동"), (details["현재 작업"], details["화물"], details["목적지"], details["모드"]));
        Assert.Equal(_plant.Stations.GetInbound(1), crane.Inbound);
        Assert.Equal(200, crane.Cells.Count);
        Assert.All(crane.Cells, c => Assert.Equal(1, c.Aisle));

        // 내용이 그대로면 목록을 바꾸지 않아 랙을 다시 그리지 않는다.
        var cells = crane.Cells;
        await vm.RefreshAsync();
        Assert.Same(cells, crane.Cells);
    }

    [Fact]
    public async Task Elevation_puts_bays_left_to_right_and_levels_bottom_up()
    {
        var cells = (await _plant.Racks.GetCellsAsync(Ct)).Where(c => c.Aisle == 1).ToList();
        Exception? error = null;
        var thread = new Thread(() => error = Record.Exception(() =>
        {
            var control = new CraneElevationControl { Cells = cells, BufferCapacity = 3, Driver = _plant.Crane(1) };
            control.Measure(new(1200, double.PositiveInfinity));
            control.Arrange(new(control.DesiredSize));

            var (station, first, last) = (control.GetBounds(0, 1), control.GetBounds(1, 1), control.GetBounds(20, 10));
            Assert.True(station.Right <= first.X && first.Right < last.X && last.Bottom < first.Y);
            Assert.True(last.Right <= control.DesiredSize.Width && last.Y >= 0 && first.Bottom < control.DesiredSize.Height);
            // 칸 사이를 이동하는 크레인은 두 셀의 가운데에 그려진다.
            Assert.Equal((control.GetBounds(4, 1).X + control.GetBounds(5, 1).X) / 2, control.GetBounds(4.5, 1).X, 6);
        }));
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(error);
    }

    private WorkTask Task(string taskNo) => _plant.Query(db => db.WorkTasks.Single(t => t.TaskNo == taskNo));

    /// <summary>1동에서 해당 상태인 셀. 입고대에서 먼 셀을 골라 이동 시간이 0이 되지 않게 한다.</summary>
    private Location Cell(LocationStatus status) => _plant.Query(db => db.Locations
        .Where(l => l.Aisle == 1 && l.Status == status && !l.IsBlocked && l.HeightClass == Domain.Items.HeightClass.High)
        .OrderByDescending(l => l.Bay).ThenBy(l => l.LocationCode).FirstOrDefault()
        ?? db.Locations.Where(l => l.Aisle == 1 && l.Status == status && !l.IsBlocked).OrderByDescending(l => l.Bay).First());

    private async Task<string> RegisterAsync(OrderType type, int qty) =>
        (await _plant.Orders.RegisterAsync(type, 5, [new OrderLineInput("ITM-A01", null, qty)], Ct)).OrderNo;

    private Task<bool> ChangeModeAsync(CraneMode mode) => _plant.OperateAsync(() => _plant.Operations.ChangeModeAsync(1, mode));

    private async Task MoveAsync(Location cell)
    {
        await _plant.OperateAsync(() => _plant.Operations.MoveManuallyAsync(1, cell.Bay, cell.Level));
        await _plant.RunAsync(Minute);
        Assert.Equal(new CranePosition(cell.Bay, cell.Level), _plant.Crane(1).GetStatus().Position);
    }

    private async Task HandleAsync(CraneCommandType type, RackSide side)
    {
        await _plant.OperateAsync(() => _plant.Operations.HandleCargoManuallyAsync(1, type, side));
        await _plant.RunAsync(Minute);
        Assert.DoesNotContain(_plant.Query(db => db.WcsToWmsMessages.ToList()), m => m.Status != InterfaceMessageStatus.Processed);
    }

    private async Task<string> RejectAsync(Func<Task> operation) =>
        (await Assert.ThrowsAsync<BusinessRuleException>(() => _plant.OperateAsync(operation))).Message;

    private Task ExecuteAsync(IAsyncRelayCommand command) => _plant.OperateAsync(() => command.ExecuteAsync(null));

    private sealed class FakeDialogs : IDialogService
    {
        public bool Answer { get; set; }

        public bool Confirm(string message) => Answer;

        public string? ShowSaveCsv(string defaultFileName) => null;
    }
}
