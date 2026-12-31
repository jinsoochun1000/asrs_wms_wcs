using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Contracts.Messages;
using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Contracts.Stations;
using AsrsDemo.Domain.Alarms;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Infrastructure.Settings;
using AsrsDemo.Wcs.Alarms;
using AsrsDemo.Wcs.Dispatching;
using AsrsDemo.Wcs.Interfacing;
using AsrsDemo.Wcs.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.Wcs.Execution;

/// <summary>
/// 크레인 한 대의 작업 실행. 모든 처리는 시뮬레이션 시계 위에서 하나씩 실행되므로 따로 잠그지 않는다.
/// 작업이 실패하면 WMS가 재할당하거나 작업자가 조치할 때까지 크레인이 그 작업을 쥔 채로 남아 다음 작업을 시작하지 않는다.
/// </summary>
internal sealed class CraneController(
    ICraneDriver driver,
    IStationDriver stations,
    IFieldHandling field,
    IDbContextFactory<AsrsDbContext> contextFactory,
    CycleDispatcher dispatcher,
    WarehouseLayout layout,
    ISimulationClock clock,
    ILogger<CraneController> logger)
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan OfflineAfter = TimeSpan.FromSeconds(5);

    private readonly Queue<CraneEvent> _events = new();
    private readonly Lock _eventLock = new();
    private double _recordedDistance = driver.GetStatus().TravelDistanceMeters;
    private volatile UtilizationMeter _utilization = new(driver.GetStatus());
    private volatile TaskExecution? _running;
    private volatile bool _isManualRequested;
    private volatile string? _lastManualResult;
    private volatile bool _isOffline;
    private (CraneMode Mode, CraneState State)? _saved;
    private volatile TaskPair? _pair;
    private ManualOperation? _manual;
    private bool _isDraining;
    private volatile bool _isStopped;

    public int CraneNo => driver.CraneNo;

    public CranePosition Position => driver.GetStatus().Position;

    public CraneActivity GetActivity()
    {
        var running = _running;
        return new CraneActivity(
            running?.TaskNo, running?.FromPos, running?.ToPos,
            _utilization.GetRate(clock.UtcNow), _isManualRequested, _lastManualResult, _isOffline)
        {
            NextTaskNo = _pair?.OutboundTaskNo,
        };
    }

    /// <summary>저장된 상태를 실제 크레인에 맞추고 이벤트를 받기 시작한다.</summary>
    public async Task AttachAsync()
    {
        await SaveStateAsync(driver.GetStatus());
        // 시뮬레이션 시각이 복원된 지금부터 가동률을 센다.
        _utilization = new UtilizationMeter(driver.GetStatus());
        driver.EventRaised += OnEventRaised;
    }

    public void Detach()
    {
        _isStopped = true;
        driver.EventRaised -= OnEventRaised;
    }

    /// <summary>쉬고 있으면 다음 작업을 시작한다. 보내지 못한 명령이 있으면 다시 보낸다.</summary>
    public async Task ContinueAsync()
    {
        if (!await CheckLinkAsync())
        {
            return;
        }

        if (await TrySwitchToManualAsync())
        {
            return;
        }

        if (_running is not null)
        {
            if (_running.CommandId is null)
            {
                await SendCommandAsync();
            }

            return;
        }

        var status = driver.GetStatus();
        if (status is not { Mode: CraneMode.Auto, State: not (CraneState.Fault or CraneState.EStop), CurrentCommand: null })
        {
            return;
        }

        await using var db = await contextFactory.CreateDbContextAsync();
        var crane = await db.Cranes.AsNoTracking().SingleAsync(c => c.CraneNo == driver.CraneNo);
        if (crane.CurrentTaskNo is { } currentTaskNo)
        {
            await ResumeAsync(db, currentTaskNo);
            return;
        }

        if (crane.LoadedLpn is not null || status.State != CraneState.Idle)
        {
            return;
        }

        var queued = await db.WorkTasks.AsNoTracking()
            .Where(t => t.CraneNo == driver.CraneNo && t.Status == WorkTaskStatus.Queued)
            .ToListAsync();
        if (queued.Count == 0)
        {
            await MoveToIdlePositionAsync(db);
        }
        else
        {
            await StartNextAsync(db, queued);
        }
    }

    /// <returns>바로 바뀌었으면 true, 하던 동작을 마친 뒤 바뀔 예정이면 false.</returns>
    public async Task<bool> ChangeModeAsync(CraneMode mode)
    {
        if (mode == CraneMode.Manual)
        {
            _isManualRequested = driver.GetStatus().Mode != CraneMode.Manual;
            return !_isManualRequested || await TrySwitchToManualAsync();
        }

        _isManualRequested = false;
        var status = driver.GetStatus();
        if (status.Mode == mode)
        {
            return true;
        }

        await using var db = await contextFactory.CreateDbContextAsync();
        if (!await db.Cranes.AnyAsync(c => c.CraneNo == CraneNo && c.CurrentTaskNo != null))
        {
            if (status.LoadedLpn is { } lpn)
            {
                throw new BusinessRuleException($"화물 {lpn}을(를) 싣고 있습니다. 셀에 내린 뒤 자동으로 바꾸세요.");
            }

            await EnsureManualMovesSettledAsync(db);
        }

        var result = await driver.ChangeModeAsync(mode, CancellationToken.None);
        return result.Accepted ? true : throw new BusinessRuleException(result.RejectReason!);
    }

    public async Task<bool> MoveManuallyAsync(int bay, int level)
    {
        EnsureManual();
        var isHome = new CranePosition(bay, level) == CranePosition.Station;
        await SendManualAsync(
            new CraneCommand(
                Guid.NewGuid(), isHome ? CraneCommandType.Home : CraneCommandType.Move, RackSide.Left, bay, level, TaskNo: null, IsManual: true),
            isHome ? "입출고대로 복귀" : $"{bay}칸 {level}층으로 이동", cellCode: null, lpn: null);
        return true;
    }

    /// <summary>
    /// 실물을 옮기면 장부도 함께 바뀌어야 하므로, 다른 작업이 예약하지 않은 셀에서만 싣고 내린다.
    /// </summary>
    public async Task<bool> HandleCargoManuallyAsync(CraneCommandType type, RackSide side)
    {
        EnsureManual();
        var status = driver.GetStatus();
        var (bay, level) = ((int)status.Position.Bay, (int)status.Position.Level);
        if (status.Position != new CranePosition(bay, level))
        {
            throw new BusinessRuleException("크레인이 셀 위치에 맞춰 서 있지 않습니다. 먼저 칸·층을 지정해 이동하세요.");
        }

        if (status.Position == CranePosition.Station)
        {
            throw new BusinessRuleException("입출고대의 화물은 입고·출고 작업으로만 옮길 수 있습니다. 셀 위치로 이동하세요.");
        }

        var code = Location.FormatCode(CraneNo, side, bay, level, depth: 1);
        await using var db = await contextFactory.CreateDbContextAsync();
        if (await db.Cranes.Where(c => c.CraneNo == CraneNo).Select(c => c.CurrentTaskNo).SingleAsync() is { } taskNo)
        {
            throw new BusinessRuleException($"끝나지 않은 작업 {taskNo}이(가) 있어 화물을 수동으로 옮길 수 없습니다.");
        }

        await EnsureManualMovesSettledAsync(db);
        var cell = await db.Locations.AsNoTracking().SingleOrDefaultAsync(l => l.LocationCode == code)
            ?? throw new BusinessRuleException($"셀 {code}이(가) 없습니다.");
        if (type == CraneCommandType.Load)
        {
            EnsureCanTake(cell);
        }
        else
        {
            await EnsureCanPutAsync(db, cell, status.LoadedLpn);
        }

        await SendManualAsync(
            new CraneCommand(Guid.NewGuid(), type, side, bay, level, TaskNo: null, IsManual: true),
            $"{code}{(type == CraneCommandType.Load ? "에서 적재" : "에 하역")}", code, status.LoadedLpn);
        return true;
    }

    private static void EnsureCanTake(Location cell)
    {
        if (cell.Status != LocationStatus.Occupied)
        {
            throw new BusinessRuleException(cell.Status == LocationStatus.OutReserved
                ? $"셀 {cell.LocationCode}의 화물은 출고 작업이 예약했습니다. 작업을 먼저 취소하세요."
                : $"셀 {cell.LocationCode}에는 실을 화물이 없습니다.");
        }
    }

    private static async Task EnsureCanPutAsync(AsrsDbContext db, Location cell, string? lpn)
    {
        if (cell.IsBlocked)
        {
            throw new BusinessRuleException($"셀 {cell.LocationCode}은(는) 사용금지입니다: {cell.BlockReason}");
        }

        if (cell.Status != LocationStatus.Empty)
        {
            throw new BusinessRuleException(cell.Status == LocationStatus.InReserved
                ? $"셀 {cell.LocationCode}은(는) 입고 작업이 예약했습니다. 다른 셀에 내리세요."
                : $"셀 {cell.LocationCode}에는 이미 화물이 있습니다.");
        }

        // 화물이 없으면 크레인의 인터록이 거부한다.
        var cargo = await (
            from pallet in db.Pallets
            where pallet.Lpn == lpn
            join item in db.Items on pallet.ItemCode equals item.ItemCode
            select new { pallet.Weight, item.HeightClass }).SingleOrDefaultAsync();
        if (cargo is not null && !cell.Fits(cargo.Weight, cargo.HeightClass))
        {
            throw new BusinessRuleException($"화물이 셀 {cell.LocationCode}의 허용 중량이나 높이를 넘습니다.");
        }
    }

    private void EnsureManual()
    {
        if (driver.GetStatus().Mode != CraneMode.Manual)
        {
            throw new BusinessRuleException("수동 모드에서만 조작할 수 있습니다. 먼저 수동으로 바꾸세요.");
        }
    }

    /// <summary>직전 수동 조작이 장부에 반영되기 전에는 셀 상태를 믿을 수 없으므로 다음 조작을 받지 않는다.</summary>
    private async Task EnsureManualMovesSettledAsync(AsrsDbContext db)
    {
        var key = ManualMovePayload.ManualKey(CraneNo);
        var unsettled = await db.WcsToWmsMessages.AsNoTracking()
            .Where(m => m.TaskNo == key && (m.Status == InterfaceMessageStatus.New || m.Status == InterfaceMessageStatus.Error))
            .Select(m => m.Status).ToListAsync();
        if (unsettled.Count > 0)
        {
            throw new BusinessRuleException(unsettled.Contains(InterfaceMessageStatus.Error)
                ? "직전 수동 조작을 장부에 반영하지 못했습니다. 인터페이스 모니터에서 오류를 재처리하세요."
                : "직전 수동 조작을 장부에 반영하는 중입니다. 잠시 뒤 다시 시도하세요.");
        }
    }

    private async Task SendManualAsync(CraneCommand command, string description, string? cellCode, string? lpn)
    {
        var ack = await driver.SendAsync(command, CancellationToken.None);
        if (!ack.Accepted)
        {
            throw new BusinessRuleException(ack.RejectReason!);
        }

        _manual = new ManualOperation(command.CommandId, command.Type, description, cellCode, lpn);
        _lastManualResult = $"{description} 중";
        logger.LogInformation("수동 조작: {CraneNo}호기 {Description}", CraneNo, description);
    }

    private async Task<bool> TrySwitchToManualAsync()
    {
        if (!_isManualRequested || _running is not null)
        {
            return false;
        }

        // 대기 위치로 이동하는 중이면 거부된다. 도착한 뒤 다음 주기에 다시 시도한다.
        if (!(await driver.ChangeModeAsync(CraneMode.Manual, CancellationToken.None)).Accepted)
        {
            return false;
        }

        _isManualRequested = false;
        _pair = null;
        logger.LogInformation("수동 모드 전환: {CraneNo}호기", CraneNo);
        return true;
    }

    private bool CanStart(WorkTask task) => task.TaskType switch
    {
        // 입고대에서는 맨 앞 파렛트만 실을 수 있다.
        WorkTaskType.Inbound => stations.GetInbound(driver.CraneNo).FirstOrDefault() == task.Lpn,
        WorkTaskType.Outbound => stations.GetOutbound(driver.CraneNo).Count < stations.BufferCapacity,
        _ => true,
    };

    private async Task StartNextAsync(AsrsDbContext db, List<WorkTask> queued)
    {
        var policy = await db.LoadSettingsAsync<PolicySettings>(SettingRows.PolicySection, CancellationToken.None);
        var pair = _pair;
        if (dispatcher.Plan(queued, CanStart, pair, policy.DualCommand, clock.UtcNow) is not { } plan)
        {
            _pair = null;
            return;
        }

        // 첫 명령을 보내기 전에 정해 둬야, 바로 실패했을 때 FailAsync가 묶음을 풀 수 있다.
        _pair = plan.NextTaskNo is { } next ? new TaskPair(plan.Task.TaskNo, next) : null;
        await StartAsync(plan.Task.TaskNo, plan.CompletesPair ? pair!.InboundTaskNo : null);
    }

    /// <param name="pairedInboundNo">복합 동작의 출고이면 방금 끝낸 입고 작업.</param>
    private async Task StartAsync(string taskNo, string? pairedInboundNo)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var task = await db.WorkTasks.SingleAsync(t => t.TaskNo == taskNo);
        if (task.Status != WorkTaskStatus.Queued || await db.HasPendingReassignAsync(taskNo))
        {
            return;
        }

        var execution = await CreateExecutionAsync(db, task, isLoaded: false);
        task.Start(clock.UtcNow);
        (await FindCraneAsync(db)).AssignTask(taskNo);
        if (pairedInboundNo is not null)
        {
            task.PairWith(pairedInboundNo);
            (await db.WorkTasks.SingleAsync(t => t.TaskNo == pairedInboundNo)).PairWith(taskNo);
        }

        Report(db, InterfaceMessageType.TaskStarted, taskNo);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        _running = execution;
        logger.LogInformation("작업 시작: {CraneNo}호기 {TaskNo} {From} → {To}", driver.CraneNo, taskNo, task.FromPos, task.ToPos);
        await SendCommandAsync();
    }

    /// <summary>실은 화물의 다음 행선지가 정해졌으면 이어서 옮긴다. 아직 멈춘 상태면 아무것도 하지 않는다.</summary>
    private async Task ResumeAsync(AsrsDbContext db, string taskNo)
    {
        var task = await db.WorkTasks.AsNoTracking().SingleAsync(t => t.TaskNo == taskNo);
        if (task.Status != WorkTaskStatus.Executing)
        {
            return;
        }

        _running = await CreateExecutionAsync(db, task, isLoaded: true);
        logger.LogInformation("작업 재개: {CraneNo}호기 {TaskNo} → {To}", driver.CraneNo, taskNo, task.ToPos);
        await SendCommandAsync();
    }

    private static async Task<TaskExecution> CreateExecutionAsync(AsrsDbContext db, WorkTask task, bool isLoaded) => new(
        task.TaskNo, task.Lpn, task.FromPos, task.ToPos,
        await GetStopAsync(db, task.FromPos), await GetStopAsync(db, task.ToPos), isLoaded);

    private async Task SendCommandAsync()
    {
        CommandAck ack;
        try
        {
            ack = await driver.SendAsync(_running!.CreateCommand(), CancellationToken.None);
        }
        catch (CraneUnreachableException ex)
        {
            // 통신이 복구되면 다음 주기에 다시 보낸다.
            logger.LogWarning("{Message}", ex.Message);
            _running!.ForgetCommand();
            return;
        }

        if (!ack.Accepted)
        {
            await FailAsync(alarmCode: null, ack.RejectReason);
        }
    }

    private async Task MoveToIdlePositionAsync(AsrsDbContext db)
    {
        var policy = await db.LoadSettingsAsync<PolicySettings>(SettingRows.PolicySection, CancellationToken.None);
        CranePosition? target = policy.IdlePosition switch
        {
            IdlePositionType.Station => CranePosition.Station,
            IdlePositionType.Center => new CranePosition((layout.Bays + 1) / 2, (layout.Levels + 1) / 2),
            _ => null,
        };
        if (target is not { } position || position == driver.GetStatus().Position)
        {
            return;
        }

        var ack = await driver.SendAsync(
            new CraneCommand(Guid.NewGuid(), CraneCommandType.Move, RackSide.Left, (int)position.Bay, (int)position.Level, TaskNo: null),
            CancellationToken.None);
        if (!ack.Accepted)
        {
            logger.LogWarning("대기 위치 이동 거부: {CraneNo}호기 {Reason}", driver.CraneNo, ack.RejectReason);
        }
    }

    private void OnEventRaised(object? sender, CraneEvent craneEvent)
    {
        if (craneEvent.Type == CraneEventType.StateChanged)
        {
            _utilization.Record(craneEvent.Status);
        }

        lock (_eventLock)
        {
            _events.Enqueue(craneEvent);
            if (_isDraining)
            {
                return;
            }

            _isDraining = true;
        }

        clock.Schedule(craneEvent.Status.ReportedAtUtc, DrainEventsAsync);
    }

    /// <summary>이벤트를 받은 순서대로 처리한다. 저장에 실패하면 순서를 지키기 위해 그 이벤트부터 다시 시도한다.</summary>
    private async Task DrainEventsAsync()
    {
        while (!_isStopped)
        {
            CraneEvent? next;
            lock (_eventLock)
            {
                if (!_events.TryPeek(out next))
                {
                    _isDraining = false;
                    return;
                }
            }

            try
            {
                await HandleAsync(next);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "{CraneNo}호기 이벤트 처리 실패. 잠시 뒤 다시 시도합니다", driver.CraneNo);
                clock.Schedule(clock.UtcNow + RetryDelay, DrainEventsAsync);
                return;
            }

            lock (_eventLock)
            {
                _events.Dequeue();
            }
        }
    }

    private async Task HandleAsync(CraneEvent craneEvent)
    {
        if (craneEvent.Type == CraneEventType.StateChanged)
        {
            await SaveStateAsync(craneEvent.Status);
            if (craneEvent.Status.State == CraneState.EStop)
            {
                await AbortCommandAsync();
            }
        }
        else if (_running is not null && craneEvent.CommandId == _running.CommandId)
        {
            if (craneEvent.Type == CraneEventType.FaultOccurred)
            {
                await FailAsync(craneEvent.AlarmCode, reason: null);
            }
            else
            {
                await CompleteStepAsync(craneEvent.Status);
            }
        }
        else if (_manual is not null && craneEvent.CommandId == _manual.CommandId)
        {
            await FinishManualAsync(_manual, craneEvent);
        }
    }

    private async Task FinishManualAsync(ManualOperation operation, CraneEvent craneEvent)
    {
        if (craneEvent.Type == CraneEventType.FaultOccurred)
        {
            await SaveAsync(db =>
            {
                db.RaiseAlarm(craneEvent.AlarmCode!, CraneNo, taskNo: null, clock.UtcNow);
                return Task.CompletedTask;
            });
            _lastManualResult = $"{operation.Description} 실패 ({craneEvent.AlarmCode} {AlarmCatalog.Get(craneEvent.AlarmCode!).Name})";
            logger.LogWarning("수동 조작 실패: {CraneNo}호기 {Description} {AlarmCode}", CraneNo, operation.Description, craneEvent.AlarmCode);
        }
        else
        {
            if (operation.CellCode is { } cellCode)
            {
                await SaveManualTransferAsync(operation, cellCode, craneEvent.Status.LoadedLpn);
            }

            _lastManualResult = $"{operation.Description} 완료";
        }

        _manual = null;
    }

    private Task SaveManualTransferAsync(ManualOperation operation, string cellCode, string? loadedLpn) => SaveAsync(async db =>
    {
        var crane = await FindCraneAsync(db);
        var isLoad = operation.Type == CraneCommandType.Load;
        var lpn = isLoad ? loadedLpn! : operation.Lpn!;
        if (isLoad)
        {
            crane.Load(lpn);
        }
        else
        {
            crane.Unload();
        }

        db.SendToWms(
            isLoad ? InterfaceMessageType.ManualPickedUp : InterfaceMessageType.ManualStored,
            ManualMovePayload.ManualKey(CraneNo), new ManualMovePayload(clock.UtcNow, lpn, cellCode), clock.UtcNow);
    });

    private async Task CompleteStepAsync(CraneStatus status)
    {
        var step = _running!.CurrentStep;
        if (step == CraneCommandType.Load)
        {
            await SaveAsync(async db =>
            {
                (await FindCraneAsync(db)).Load(_running.Lpn);
                Report(db, InterfaceMessageType.PickedUp, _running.TaskNo);
            });
        }
        else if (step == CraneCommandType.Unload)
        {
            await SaveAsync(async db => CompleteTask(db, await FindTaskAsync(db), await FindCraneAsync(db), status));
            _recordedDistance = status.TravelDistanceMeters;
            logger.LogInformation("작업 완료: {CraneNo}호기 {TaskNo}", driver.CraneNo, _running.TaskNo);
            _running = null;
            await TryContinueAsync();
            return;
        }

        _running.MoveToNextStep();
        await TryContinueAsync();
    }

    /// <summary>여기서 실패해도 이미 저장한 이벤트를 다시 처리하지 않는다. 다음 주기에 이어서 한다.</summary>
    private async Task TryContinueAsync()
    {
        try
        {
            await ContinueAsync();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "{CraneNo}호기의 다음 동작을 시작하지 못했습니다. 다음 주기에 다시 시도합니다", driver.CraneNo);
        }
    }

    private void CompleteTask(AsrsDbContext db, WorkTask task, Crane crane, CraneStatus status)
    {
        task.Complete(clock.UtcNow);
        crane.Unload();
        crane.ReleaseTask();
        // 대기 위치로 오간 거리도 빠뜨리지 않도록 지난 기록 이후의 이동을 모두 더한다.
        crane.RecordCycle(status.TravelDistanceMeters - _recordedDistance);
        Report(db, InterfaceMessageType.TaskCompleted, task.TaskNo);
    }

    /// <summary>실행 중이던 명령이 결과 없이 끊겼을 때, 화물이 실제로 옮겨진 데까지 반영하고 멈춘다.</summary>
    private async Task AbortCommandAsync()
    {
        if (_running is not null)
        {
            await FailAsync(alarmCode: null, "비상정지로 중단됐습니다.");
        }

        if (_manual is { } manual)
        {
            var loadedLpn = driver.GetStatus().LoadedLpn;
            if (manual.CellCode is { } cellCode && loadedLpn is not null == (manual.Type == CraneCommandType.Load))
            {
                await SaveManualTransferAsync(manual, cellCode, loadedLpn);
            }

            _lastManualResult = $"{manual.Description} 중단";
            _manual = null;
        }
    }

    private async Task FailAsync(string? alarmCode, string? reason)
    {
        _pair = null;
        var (taskNo, lpn) = (_running!.TaskNo, _running.Lpn);
        var status = driver.GetStatus();
        var isCompleted = false;
        await SaveAsync(async db =>
        {
            var task = await FindTaskAsync(db);
            var crane = await FindCraneAsync(db);
            if (crane.LoadedLpn == lpn && status.LoadedLpn is null)
            {
                // 화물은 이미 내려놓았고 포크를 되돌리다가 멈췄다.
                CompleteTask(db, task, crane, status);
                isCompleted = true;
                return;
            }

            if (crane.LoadedLpn is null && status.LoadedLpn == lpn)
            {
                crane.Load(lpn);
                Report(db, InterfaceMessageType.PickedUp, taskNo);
            }

            task.Fail();
            db.SendToWms(
                InterfaceMessageType.TaskFailed, taskNo, new TaskReportPayload(clock.UtcNow, alarmCode, reason), clock.UtcNow);
            if (alarmCode is not null)
            {
                db.RaiseAlarm(alarmCode, CraneNo, taskNo, clock.UtcNow);
            }
        });
        _running = null;
        if (isCompleted)
        {
            _recordedDistance = status.TravelDistanceMeters;
            logger.LogWarning("작업 완료 직후 멈춤: {CraneNo}호기 {TaskNo} {Reason}", CraneNo, taskNo, reason);
            return;
        }

        logger.LogError("작업 실패: {CraneNo}호기 {TaskNo} {AlarmCode} {Reason}", driver.CraneNo, taskNo, alarmCode, reason);
    }

    /// <summary>이상이나 비상정지로 멈춘 크레인을 푼다. 작업자가 상황을 확인했다는 뜻으로 알람 확인을 먼저 요구한다.</summary>
    public async Task ResetAsync()
    {
        if (driver.GetStatus().State is not (CraneState.Fault or CraneState.EStop))
        {
            throw new BusinessRuleException($"{CraneNo}호기는 리셋할 이상이 없습니다.");
        }

        await using (var db = await contextFactory.CreateDbContextAsync())
        {
            if (await db.Alarms.AnyAsync(a => a.Status == AlarmStatus.Raised && (a.CraneNo == CraneNo || a.CraneNo == null)
                && (a.Code == CraneAlarmCodes.ForkTimeout || a.Code == CraneAlarmCodes.EmergencyStop)))
            {
                throw new BusinessRuleException($"{CraneNo}호기를 멈춘 알람을 먼저 확인하세요.");
            }
        }

        await driver.ResetAsync(CancellationToken.None);
        await SaveAsync(async db =>
        {
            await db.RecordActionAsync(CraneAlarmCodes.ForkTimeout, CraneNo, "크레인 리셋");
            await db.RecordActionAsync(CraneAlarmCodes.EmergencyStop, craneNo: null, $"{CraneNo}호기 리셋");
        });
        logger.LogInformation("크레인 리셋: {CraneNo}호기", CraneNo);
    }

    /// <summary>멈춘 작업을 작업자가 고른 대로 처리한다.</summary>
    public async Task<bool> RecoverTaskAsync(string taskNo, TaskRecovery recovery)
    {
        var status = driver.GetStatus();
        if (_isOffline || status.ReportedAtUtc < clock.UtcNow)
        {
            throw new CraneUnreachableException(CraneNo);
        }

        if (status.State is CraneState.Fault or CraneState.EStop)
        {
            throw new BusinessRuleException($"{CraneNo}호기를 먼저 리셋하세요.");
        }

        if (status.CurrentCommand is not null)
        {
            throw new BusinessRuleException($"{CraneNo}호기가 움직이고 있습니다. 멈춘 뒤 다시 시도하세요.");
        }

        await SaveAsync(async db =>
        {
            var task = await db.WorkTasks.SingleOrDefaultAsync(t => t.TaskNo == taskNo);
            var crane = await FindCraneAsync(db);
            if (task is not { Status: WorkTaskStatus.Error } || crane.CurrentTaskNo != taskNo)
            {
                throw new BusinessRuleException($"작업 {taskNo}은(는) 이미 처리됐습니다.");
            }

            var pending = await db.GetPendingStatusesAsync(taskNo);
            if (pending.Count > 0)
            {
                throw new BusinessRuleException(pending.Contains(InterfaceMessageStatus.Error)
                    ? "이 작업의 메시지 처리에 실패했습니다. 인터페이스 모니터에서 오류를 재처리하세요."
                    : "WMS가 이 작업을 처리하는 중입니다. 잠시 뒤 다시 시도하세요.");
            }

            var action = recovery switch
            {
                TaskRecovery.Resume => await ResumeStoppedAsync(db, task, crane),
                TaskRecovery.Complete => await CompleteByHandAsync(db, task, crane),
                TaskRecovery.Cancel => await CancelStoppedAsync(db, task, crane),
                _ => throw new ArgumentOutOfRangeException(nameof(recovery), recovery, null),
            };
            await db.RecordTaskActionAsync(taskNo, $"작업자: {action}");
            logger.LogWarning("멈춘 작업 처리: {CraneNo}호기 {TaskNo} {Action}", CraneNo, taskNo, action);
        });
        return true;
    }

    private async Task<string> ResumeStoppedAsync(AsrsDbContext db, WorkTask task, Crane crane)
    {
        if (crane.LoadedLpn is null)
        {
            task.Enqueue();
            crane.ReleaseTask();
            return "처음부터 다시 실행";
        }

        if (await db.Locations.AnyAsync(l => l.LocationCode == task.ToPos && l.IsBlocked))
        {
            Report(db, InterfaceMessageType.ReassignRequested, task.TaskNo);
            return "넣을 셀 재할당 요청";
        }

        task.Start(clock.UtcNow);
        return "이어서 실행";
    }

    private async Task<string> CompleteByHandAsync(AsrsDbContext db, WorkTask task, Crane crane)
    {
        if (crane.LoadedLpn is null)
        {
            Report(db, InterfaceMessageType.PickedUp, task.TaskNo);
        }
        else
        {
            crane.Unload();
        }

        task.Complete(clock.UtcNow);
        crane.ReleaseTask();
        Report(db, InterfaceMessageType.TaskCompleted, task.TaskNo);
        var weight = await GetWeightAsync(db, task.Lpn);
        ThrowIfRejected(task.TaskType == WorkTaskType.Outbound
            ? field.PlaceAtOutbound(task.Lpn, weight, CraneNo)
            : await PlaceInCellAsync(db, task.Lpn, weight, task.ToPos));
        return "직접 옮기고 완료 처리";
    }

    private async Task<string> CancelStoppedAsync(AsrsDbContext db, WorkTask task, Crane crane)
    {
        task.Cancel();
        crane.ReleaseTask();
        Report(db, InterfaceMessageType.TaskCancelled, task.TaskNo);
        if (crane.LoadedLpn is null)
        {
            return "작업 취소";
        }

        crane.Unload();
        if (task.TaskType == WorkTaskType.Inbound)
        {
            field.TakeOffCrane(task.Lpn, CraneNo);
            return "화물을 내려 반려하고 작업 취소";
        }

        var source = await db.Locations.AsNoTracking().SingleAsync(l => l.LocationCode == task.FromPos);
        if (source is not { Status: LocationStatus.Empty, IsBlocked: false })
        {
            throw new BusinessRuleException(
                $"화물을 꺼낸 셀 {task.FromPos}을(를) 다시 쓸 수 없어 취소할 수 없습니다. 이어서 실행하거나 완료 처리하세요.");
        }

        ThrowIfRejected(await PlaceInCellAsync(db, task.Lpn, await GetWeightAsync(db, task.Lpn), task.FromPos));
        return $"화물을 {task.FromPos}에 되돌리고 작업 취소";
    }

    private async Task<string?> PlaceInCellAsync(AsrsDbContext db, string lpn, double weight, string code)
    {
        var cell = await db.Locations.AsNoTracking().SingleAsync(l => l.LocationCode == code);
        return field.PlaceInCell(lpn, weight, cell.Aisle, cell.Side, cell.Bay, cell.Level);
    }

    private static Task<double> GetWeightAsync(AsrsDbContext db, string lpn) =>
        db.Pallets.Where(p => p.Lpn == lpn).Select(p => p.Weight).SingleAsync();

    private static void ThrowIfRejected(string? reason)
    {
        if (reason is not null)
        {
            throw new BusinessRuleException($"처리할 수 없습니다. {reason}");
        }
    }

    /// <summary>크레인이 상태를 보내고 있는지 확인하고, 끊겼다 이어졌으면 그 사이 놓친 결과를 따라잡는다.</summary>
    /// <returns>지금 명령을 보낼 수 있으면 true.</returns>
    private async Task<bool> CheckLinkAsync()
    {
        var (status, now) = (driver.GetStatus(), clock.UtcNow);
        if (status.ReportedAtUtc < now)
        {
            if (!_isOffline && now - status.ReportedAtUtc >= OfflineAfter)
            {
                await SaveAsync(async db =>
                {
                    (await FindCraneAsync(db)).ChangeMode(CraneMode.Offline);
                    db.RaiseAlarm(CraneAlarmCodes.LinkLost, CraneNo, _running?.TaskNo, now);
                });
                _saved = null;
                _isOffline = true;
                _utilization.Record(status with { Mode = CraneMode.Offline, ReportedAtUtc = now });
                logger.LogError("통신 끊김: {CraneNo}호기를 오프라인으로 바꿨습니다", CraneNo);
            }

            return false;
        }

        if (_isOffline)
        {
            await SaveAsync(db => db.RecordActionAsync(CraneAlarmCodes.LinkLost, CraneNo, "통신 복구, 상태를 다시 조회해 재개"));
            _isOffline = false;
            logger.LogWarning("통신 복구: {CraneNo}호기", CraneNo);
        }

        _utilization.Record(status);
        await CatchUpAsync(status);
        return true;
    }

    private async Task CatchUpAsync(CraneStatus status)
    {
        lock (_eventLock)
        {
            // 받은 이벤트가 남아 있으면 놓친 것이 아니라 곧 차례대로 처리된다.
            if (_events.Count > 0)
            {
                return;
            }
        }

        if (_saved != (status.Mode, status.State))
        {
            await SaveStateAsync(status);
        }

        if ((_running?.CommandId ?? _manual?.CommandId) is not { } commandId || status.CurrentCommand is not null)
        {
            return;
        }

        if (status.LastResult is { } result && result.CommandId == commandId)
        {
            await HandleAsync(new CraneEvent(
                result.AlarmCode is null ? CraneEventType.CommandCompleted : CraneEventType.FaultOccurred,
                commandId, result.AlarmCode, status));
        }
        else
        {
            await AbortCommandAsync();
        }
    }

    private async Task SaveStateAsync(CraneStatus status)
    {
        await SaveAsync(async db =>
        {
            var crane = await FindCraneAsync(db);
            crane.ChangeMode(status.Mode);
            if (crane.State != status.State)
            {
                crane.Synchronize(status.State, status.Position);
                db.Add(new CraneEventLog(
                    driver.CraneNo, status.State, status.Position.Bay, status.Position.Level, crane.CurrentTaskNo, status.ReportedAtUtc));
            }
        });
        _saved = (status.Mode, status.State);
    }

    private async Task SaveAsync(Func<AsrsDbContext, Task> change)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await change(db);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    private void Report(AsrsDbContext db, InterfaceMessageType type, string taskNo) =>
        db.SendToWms(type, taskNo, new TaskReportPayload(clock.UtcNow), clock.UtcNow);

    private Task<Crane> FindCraneAsync(AsrsDbContext db) => db.Cranes.SingleAsync(c => c.CraneNo == driver.CraneNo);

    private Task<WorkTask> FindTaskAsync(AsrsDbContext db)
    {
        var taskNo = _running!.TaskNo;
        return db.WorkTasks.SingleAsync(t => t.TaskNo == taskNo);
    }

    private static async Task<CraneStop> GetStopAsync(AsrsDbContext db, string position) =>
        StationCode.IsStation(position)
            ? CraneStop.Station
            : CraneStop.At(await db.Locations.AsNoTracking().SingleAsync(l => l.LocationCode == position));

    /// <param name="CellCode">적재·하역한 셀. 이동이면 null.</param>
    /// <param name="Lpn">하역할 화물.</param>
    private sealed record ManualOperation(Guid CommandId, CraneCommandType Type, string Description, string? CellCode, string? Lpn);
}
