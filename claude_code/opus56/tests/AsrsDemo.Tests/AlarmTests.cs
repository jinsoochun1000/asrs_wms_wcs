using AsrsDemo.App.Services;
using AsrsDemo.App.ViewModels;
using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Domain.Alarms;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Wcs.Operations;
using AsrsDemo.Wms.Orders;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging.Abstractions;
using Wpf.Ui.Controls;

namespace AsrsDemo.Tests;

/// <summary>이상 처리(E101~E901), 알람, 비상정지, 재시작 복구를 화면을 뺀 전체 구성으로 확인한다.</summary>
public sealed class AlarmTests : IAsyncLifetime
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
    public async Task Double_storage_blocks_the_cell_and_finishes_in_another_cell_of_the_aisle()
    {
        var order = await RegisterAsync(OrderType.Inbound, 6);
        _plant.Faults.Inject(1, CraneAlarmCodes.DoubleStorage);

        await _plant.RunUntilAsync(db => IsCompleted(db, order), Hour);
        await _plant.RunAsync(Settle);

        var alarm = Alarm(CraneAlarmCodes.DoubleStorage);
        var blocked = _plant.Query(db => db.Locations.Single(l => l.BlockReason != null && l.BlockReason.StartsWith("E101")));
        var task = Task(alarm.TaskNo!);
        Assert.Equal((WorkTaskStatus.Completed, 1), (task.Status, task.CraneNo));
        Assert.NotEqual(blocked.LocationCode, task.ToPos);
        Assert.Equal((1, true, LocationStatus.Empty), (blocked.Aisle, blocked.IsBlocked, blocked.Status));
        Assert.NotNull(alarm.ActionNote);
        Assert.Equal(366, StockCount());
        _plant.AssertLedgerMatchesReality(blocked.LocationCode);
    }

    [Fact]
    public async Task Empty_retrieval_holds_the_stock_and_finishes_with_other_stock()
    {
        var order = await RegisterAsync(OrderType.Outbound, 6);
        _plant.Faults.Inject(1, CraneAlarmCodes.EmptyRetrieval);

        await _plant.RunUntilAsync(db => IsCompleted(db, order), Hour);
        await _plant.RunAsync(Settle);

        var alarm = Alarm(CraneAlarmCodes.EmptyRetrieval);
        var blocked = _plant.Query(db => db.Locations.Single(l => l.BlockReason != null && l.BlockReason.StartsWith("E102")));
        var held = _plant.Query(db => db.Pallets.Single(p => p.LocationCode == blocked.LocationCode));
        Assert.True(held.HoldFlag);
        Assert.NotEqual(held.Lpn, Task(alarm.TaskNo!).Lpn);
        Assert.Equal(WorkTaskStatus.Completed, Task(alarm.TaskNo!).Status);
        Assert.Equal(6, _plant.Query(db => db.StockTransactions.Count(t => t.TxType == StockTransactionType.Outbound)));
        _plant.AssertLedgerMatchesReality(blocked.LocationCode);
    }

    [Fact]
    public async Task Empty_retrieval_without_other_stock_becomes_a_shortage()
    {
        var total = _plant.Query(db => db.Pallets.Count(p => p.ItemCode == "ITM-A01"));
        var order = await RegisterAsync(OrderType.Outbound, total);
        var tasks = (await _plant.Orders.GetDetailAsync(order, Ct)).Tasks.Count;
        _plant.Faults.Inject(1, CraneAlarmCodes.EmptyRetrieval);

        await _plant.RunUntilAsync(db => db.Alarms.Any(), Hour);
        await _plant.RunUntilAsync(db => db.WorkTasks.All(t => t.Status == WorkTaskStatus.Completed || t.Status == WorkTaskStatus.Cancelled), Hour);
        await _plant.RunAsync(Settle);

        Assert.Equal(WorkTaskStatus.Cancelled, Task(Alarm(CraneAlarmCodes.EmptyRetrieval).TaskNo!).Status);
        Assert.Equal(tasks - 1, _plant.Query(db => db.WorkOrders.Where(o => o.OrderNo == order).SelectMany(o => o.Lines).Sum(l => l.CompletedQty)));
        Assert.Equal((null, null), Held(1));
    }

    [Fact]
    public async Task Overweight_pallet_is_returned_from_the_inbound_station()
    {
        var order = await RegisterAsync(OrderType.Inbound, 6);
        _plant.Faults.Inject(1, CraneAlarmCodes.Overweight);

        await _plant.RunUntilAsync(db => db.WorkTasks.Count(t => t.Status == WorkTaskStatus.Completed) == 5, Hour);
        await _plant.RunAsync(Settle);

        var task = Task(Alarm(CraneAlarmCodes.Overweight).TaskNo!);
        Assert.Equal(WorkTaskStatus.Cancelled, task.Status);
        Assert.Equal(PalletPositionType.Returned, Pallet(task.Lpn).PositionType);
        Assert.Empty(_plant.Stations.GetInbound(1));
        Assert.Equal(5, _plant.Query(db => db.WorkOrders.Where(o => o.OrderNo == order).SelectMany(o => o.Lines).Sum(l => l.AllocatedQty)));
        Assert.Equal(365, StockCount());
        _plant.AssertLedgerMatchesReality();
    }

    [Theory]
    [InlineData(OrderType.Inbound, TaskRecovery.Resume)]
    [InlineData(OrderType.Inbound, TaskRecovery.Complete)]
    [InlineData(OrderType.Inbound, TaskRecovery.Cancel)]
    [InlineData(OrderType.Outbound, TaskRecovery.Resume)]
    [InlineData(OrderType.Outbound, TaskRecovery.Complete)]
    [InlineData(OrderType.Outbound, TaskRecovery.Cancel)]
    public async Task Fork_fault_waits_for_reset_and_the_operators_choice(OrderType type, TaskRecovery recovery)
    {
        await RegisterAsync(type, 3);
        _plant.Faults.Inject(1, CraneAlarmCodes.ForkTimeout);
        await _plant.RunUntilAsync(db => db.Alarms.Any(), Hour);
        await _plant.RunAsync(TimeSpan.FromMinutes(1));
        var alarm = Alarm(CraneAlarmCodes.ForkTimeout);
        var task = Task(alarm.TaskNo!);
        Assert.Equal((WorkTaskStatus.Error, CraneState.Fault), (task.Status, State(1)));

        Assert.Contains("리셋", await RejectAsync(() => RecoverAsync(task, recovery)));
        Assert.Contains("확인", await RejectAsync(() => _plant.Operations.ResetAsync(1)));
        await _plant.Alarms.AcknowledgeAsync(alarm.Id, Ct);
        await _plant.OperateAsync(() => _plant.Operations.ResetAsync(1));
        await _plant.RunAsync(TimeSpan.FromMinutes(1));
        Assert.Equal((WorkTaskStatus.Error, CraneState.Idle), (Task(task.TaskNo).Status, State(1)));
        Assert.Contains("먼저 고르세요", (await Assert.ThrowsAsync<BusinessRuleException>(() => _plant.Alarms.ClearAsync(alarm.Id, "점검", Ct))).Message);

        await _plant.OperateAsync(() => RecoverAsync(task, recovery));
        await FinishAsync();

        Assert.Equal(recovery == TaskRecovery.Cancel ? WorkTaskStatus.Cancelled : WorkTaskStatus.Completed, Task(task.TaskNo).Status);
        await _plant.Alarms.ClearAsync(alarm.Id, "점검", Ct);
        var cleared = Alarm(CraneAlarmCodes.ForkTimeout);
        Assert.Equal(AlarmStatus.Cleared, cleared.Status);
        Assert.Contains("작업자", cleared.ActionNote);
        Assert.EndsWith("점검", cleared.ActionNote);
        await AssertCraneWorksAsync();
        _plant.AssertLedgerMatchesReality();
    }

    [Fact]
    public async Task Short_silence_is_ignored_but_five_seconds_turns_the_crane_offline()
    {
        await RegisterAsync(OrderType.Outbound, 6);
        await _plant.RunUntilAsync(db => db.WorkTasks.Any(t => t.CraneNo == 1 && t.Status == WorkTaskStatus.Executing), Hour);
        _plant.Faults.Inject(1, CraneAlarmCodes.LinkLost);
        await _plant.RunAsync(TimeSpan.FromSeconds(3));
        _plant.Faults.RestoreLink(1);
        await _plant.RunAsync(Settle);
        Assert.Empty(_plant.Query(db => db.Alarms.ToList()));

        _plant.Faults.Inject(1, CraneAlarmCodes.LinkLost);
        await _plant.RunAsync(TimeSpan.FromSeconds(7));
        Assert.True(_plant.Operations.GetActivity(1).IsOffline);
        Assert.Equal(CraneMode.Offline, _plant.Query(db => db.Cranes.Single(c => c.CraneNo == 1).Mode));
        // 끊긴 사이 크레인이 하던 동작은 끝나고, 복구하면 그 결과부터 이어간다.
        await _plant.RunAsync(TimeSpan.FromMinutes(3));
        var alarm = Alarm(CraneAlarmCodes.LinkLost);
        await _plant.Alarms.AcknowledgeAsync(alarm.Id, Ct);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _plant.Alarms.ClearAsync(alarm.Id, "점검", Ct));
        // 오프라인인 크레인에는 새로 할당하지 않는다.
        var next = await RegisterAsync(OrderType.Inbound, 3);
        Assert.All((await _plant.Orders.GetDetailAsync(next, Ct)).Tasks, t => Assert.NotEqual(1, t.CraneNo));

        _plant.Faults.RestoreLink(1);
        await FinishAsync();

        Assert.False(_plant.Operations.GetActivity(1).IsOffline);
        Assert.All(_plant.Query(db => db.WorkTasks.ToList()), t => Assert.Equal(WorkTaskStatus.Completed, t.Status));
        await _plant.Alarms.ClearAsync(alarm.Id, "", Ct);
        _plant.AssertLedgerMatchesReality();
    }

    [Theory]
    [InlineData(CraneState.MovingToSource)]
    [InlineData(CraneState.Loading)]
    [InlineData(CraneState.MovingToDest)]
    [InlineData(CraneState.Unloading)]
    public async Task Emergency_stop_needs_release_and_reset_before_work_continues(CraneState stopAt)
    {
        await RegisterAsync(OrderType.Outbound, 6);
        await RunUntilStateAsync(stopAt);
        await _plant.RunAsync(TimeSpan.FromMilliseconds(stopAt is CraneState.Loading or CraneState.Unloading ? 3500 : 100));

        await _plant.Operations.EmergencyStopAsync();
        Assert.All(_plant.Drivers, d => Assert.Equal(CraneState.EStop, d.GetStatus().State));
        var position = _plant.Crane(1).GetStatus().Position;
        await _plant.RunAsync(TimeSpan.FromMinutes(1));
        Assert.Equal(position, _plant.Crane(1).GetStatus().Position);

        var alarm = Alarm(CraneAlarmCodes.EmergencyStop);
        await _plant.Alarms.AcknowledgeAsync(alarm.Id, Ct);
        Assert.Contains("해제", await RejectAsync(() => _plant.Operations.ResetAsync(1)));
        await _plant.Operations.ReleaseEmergencyStopAsync();
        await _plant.RunAsync(TimeSpan.FromMinutes(1));
        Assert.All(_plant.Drivers, d => Assert.Equal(CraneState.EStop, d.GetStatus().State));

        await ResetAllAsync();
        await RecoverAllAsync(TaskRecovery.Resume);
        await FinishAsync();

        Assert.All(_plant.Query(db => db.WorkTasks.ToList()), t => Assert.Equal(WorkTaskStatus.Completed, t.Status));
        await _plant.Alarms.ClearAsync(alarm.Id, "", Ct);
        _plant.AssertLedgerMatchesReality();
    }

    [Fact]
    public async Task Emergency_stop_works_while_paused_and_survives_a_restart()
    {
        await RegisterAsync(OrderType.Outbound, 6);
        await RunUntilStateAsync(CraneState.MovingToDest);
        _plant.Clock.Pause();
        await _plant.Operations.EmergencyStopAsync();
        Assert.All(_plant.Drivers, d => Assert.Equal(CraneState.EStop, d.GetStatus().State));

        await RestartAsync();

        Assert.True(_plant.Operations.IsEmergencyStopped);
        Assert.All(_plant.Drivers, d => Assert.Equal(CraneState.EStop, d.GetStatus().State));
        await _plant.Operations.ReleaseEmergencyStopAsync();
        await _plant.Alarms.AcknowledgeAsync(Alarm(CraneAlarmCodes.EmergencyStop).Id, Ct);
        await ResetAllAsync();
        await RecoverAllAsync(TaskRecovery.Resume);
        await FinishAsync();
        Assert.All(_plant.Query(db => db.WorkTasks.ToList()), t => Assert.Equal(WorkTaskStatus.Completed, t.Status));
        _plant.AssertLedgerMatchesReality();
    }

    [Theory]
    [InlineData(TaskRecovery.Resume, true)]
    [InlineData(TaskRecovery.Complete, true)]
    [InlineData(TaskRecovery.Cancel, true)]
    [InlineData(TaskRecovery.Resume, false)]
    [InlineData(TaskRecovery.Complete, false)]
    [InlineData(TaskRecovery.Cancel, false)]
    public async Task Interrupted_task_waits_for_a_choice_after_restart(TaskRecovery recovery, bool isLoaded)
    {
        await RegisterAsync(OrderType.Outbound, 6);
        await RunUntilStateAsync(isLoaded ? CraneState.MovingToDest : CraneState.MovingToSource);
        await _plant.RunAsync(TimeSpan.FromMilliseconds(100));
        var taskNo = _plant.Operations.GetActivity(1).TaskNo!;

        await RestartAsync();
        await _plant.RunAsync(TimeSpan.FromMinutes(1));

        // 고르기 전에는 이 크레인의 대기 작업도 시작하지 않는다.
        var stopped = Assert.Single(await _plant.Alarms.GetStoppedTasksAsync(Ct), t => t.CraneNo == 1);
        Assert.Equal((taskNo, isLoaded), (stopped.TaskNo, stopped.IsLoaded));
        Assert.NotEmpty(stopped.Reason);
        Assert.Null(_plant.Operations.GetActivity(1).TaskNo);

        await RecoverAllAsync(recovery);
        await FinishAsync();

        Assert.Equal(recovery == TaskRecovery.Cancel ? WorkTaskStatus.Cancelled : WorkTaskStatus.Completed, Task(taskNo).Status);
        Assert.Empty(await _plant.Alarms.GetStoppedTasksAsync(Ct));
        await AssertCraneWorksAsync();
        _plant.AssertLedgerMatchesReality();
    }

    [Fact]
    public async Task Alarm_screen_walks_through_acknowledge_reset_recover_and_clear()
    {
        var dialogs = new FakeDialogs();
        var vm = new AlarmViewModel(_plant.Alarms, _plant.Operations, new FaultInjectionViewModel(_plant.Faults, _plant.Drivers), _plant.Drivers, dialogs, NullLogger<AlarmViewModel>.Instance);
        await RegisterAsync(OrderType.Outbound, 3);
        vm.FaultInjection.SelectedFault = FaultInjectionViewModel.Faults.Single(f => f.Code == CraneAlarmCodes.ForkTimeout);
        vm.FaultInjection.InjectCommand.Execute(null);
        Assert.StartsWith("1호기", vm.FaultInjection.Result);
        await _plant.RunUntilAsync(db => db.Alarms.Any(), Hour);
        await _plant.RunAsync(Settle);
        await vm.ActivateAsync();

        vm.SelectedAlarm = Assert.Single(vm.Alarms);
        Assert.Contains("포크", vm.Guide);
        Assert.False(vm.ResetCommand.CanExecute(null) || vm.ClearCommand.CanExecute(null));
        await vm.AcknowledgeCommand.ExecuteAsync(null);
        Assert.False(vm.AcknowledgeCommand.CanExecute(null));
        await ExecuteAsync(vm.ResetCommand);
        Assert.Equal(InfoBarSeverity.Success, vm.NoticeSeverity);
        await _plant.RunAsync(Settle);

        vm.SelectedTask = Assert.Single(vm.StoppedTasks);
        await ExecuteAsync(vm.CancelCommand);
        Assert.True(vm.HasStoppedTasks);
        dialogs.Answer = true;
        await ExecuteAsync(vm.CancelCommand);
        Assert.False(vm.HasStoppedTasks);

        vm.NoteText = "포크 점검";
        await vm.ClearCommand.ExecuteAsync(null);
        Assert.Empty(vm.Alarms);
        vm.SelectedFilter = AlarmViewModel.Filters[1];
        // 표시 범위를 바꾸면 화면 밖에서 다시 조회하므로 끝날 때까지 기다린다.
        for (var i = 0; i < 100 && vm.Alarms.Count == 0; i++)
        {
            await System.Threading.Tasks.Task.Delay(50, Ct);
        }

        Assert.EndsWith("포크 점검", Assert.Single(vm.Alarms).ActionNote);
    }

    [Fact]
    public async Task Home_returns_a_manual_crane_to_the_station()
    {
        await _plant.OperateAsync(() => _plant.Operations.ChangeModeAsync(1, CraneMode.Manual));
        await _plant.OperateAsync(() => _plant.Operations.MoveManuallyAsync(1, 10, 5));
        await _plant.RunAsync(TimeSpan.FromMinutes(1));
        var vm = new ManualControlViewModel(
            _plant.Drivers, _plant.Stations, _plant.Operations, _plant.Racks, NullLogger<ManualControlViewModel>.Instance);
        await vm.ActivateAsync();

        await ExecuteAsync(vm.HomeCommand);
        await _plant.RunAsync(TimeSpan.FromMinutes(1));

        Assert.Equal(CranePosition.Station, _plant.Crane(1).GetStatus().Position);
        Assert.EndsWith("완료", _plant.Operations.GetActivity(1).LastManualResult);
    }

    private static bool IsCompleted(Infrastructure.Persistence.AsrsDbContext db, string order) =>
        db.WorkOrders.Single(o => o.OrderNo == order).Status == OrderStatus.Completed;

    private WorkTask Task(string taskNo) => _plant.Query(db => db.WorkTasks.Single(t => t.TaskNo == taskNo));

    private Pallet Pallet(string lpn) => _plant.Query(db => db.Pallets.Single(p => p.Lpn == lpn));

    private Alarm Alarm(string code) => _plant.Query(db => db.Alarms.Single(a => a.Code == code));

    private int StockCount() => _plant.Query(db => db.Pallets.Count(p => p.PositionType == PalletPositionType.Rack));

    private CraneState State(int craneNo) => _plant.Crane(craneNo).GetStatus().State;

    private (string? TaskNo, string? Lpn) Held(int craneNo) =>
        _plant.Query(db => db.Cranes.Where(c => c.CraneNo == craneNo).AsEnumerable().Select(c => (c.CurrentTaskNo, c.LoadedLpn)).Single());

    private async Task<string> RegisterAsync(OrderType type, int qty) =>
        (await _plant.Orders.RegisterAsync(type, 5, [new OrderLineInput("ITM-A01", null, qty)], Ct)).OrderNo;

    private Task RecoverAsync(WorkTask task, TaskRecovery recovery) =>
        _plant.Operations.RecoverTaskAsync(task.CraneNo, task.TaskNo, recovery);

    private async Task RecoverAllAsync(TaskRecovery recovery)
    {
        foreach (var task in _plant.Query(db => db.WorkTasks.Where(t => t.Status == WorkTaskStatus.Error).ToList()))
        {
            await _plant.OperateAsync(() => RecoverAsync(task, recovery));
        }
    }

    private async Task ResetAllAsync()
    {
        foreach (var driver in _plant.Drivers)
        {
            await _plant.OperateAsync(() => _plant.Operations.ResetAsync(driver.CraneNo));
        }

        await _plant.RunAsync(TimeSpan.FromSeconds(30));
    }

    private async Task RunUntilStateAsync(CraneState state)
    {
        var deadline = _plant.Clock.UtcNow + Hour;
        while (State(1) != state)
        {
            Assert.True(_plant.Clock.UtcNow < deadline);
            await _plant.RunAsync(TimeSpan.FromMilliseconds(100));
        }
    }

    /// <summary>모든 작업이 끝나고 장부에 반영될 때까지 진행한다.</summary>
    private async Task FinishAsync()
    {
        await _plant.RunUntilAsync(db => db.WorkTasks.All(t => t.Status == WorkTaskStatus.Completed || t.Status == WorkTaskStatus.Cancelled), Hour);
        await _plant.RunAsync(Settle);
        Assert.DoesNotContain(_plant.Query(db => db.WcsToWmsMessages.ToList()), m => m.Status != InterfaceMessageStatus.Processed);
        Assert.DoesNotContain(_plant.Query(db => db.WmsToWcsMessages.ToList()), m => m.Status != InterfaceMessageStatus.Processed);
    }

    /// <summary>처리를 마친 크레인이 새 작업을 다시 할 수 있는지 확인한다.</summary>
    private async Task AssertCraneWorksAsync()
    {
        Assert.Equal((null, null), Held(1));
        var order = await RegisterAsync(OrderType.Inbound, 6);
        Assert.Contains((await _plant.Orders.GetDetailAsync(order, Ct)).Tasks, t => t.CraneNo == 1);
        await FinishAsync();
        Assert.True(_plant.Query(db => IsCompleted(db, order)));
    }

    private async Task RestartAsync()
    {
        await _plant.DisposeAsync();
        _plant = await SimulatedPlant.StartAsync(_database);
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
