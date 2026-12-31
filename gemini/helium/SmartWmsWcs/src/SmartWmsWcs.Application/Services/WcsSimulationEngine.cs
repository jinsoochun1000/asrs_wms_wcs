using SmartWmsWcs.Application.Models;
using SmartWmsWcs.Application.Policies;
using SmartWmsWcs.Domain.Entities;
using SmartWmsWcs.Domain.Enums;
using SmartWmsWcs.Domain.Interfaces;
using SmartWmsWcs.Domain.Models;

namespace SmartWmsWcs.Application.Services;

public class WcsSimulationEngine
{
    private readonly WarehouseStateStore _store;
    private readonly IWmsRepository _repository;
    private readonly ILogWriter _logger;
    private readonly WarehouseConfig _config;
    private readonly Dictionary<SchedulingPolicyType, ISchedulingPolicy> _schedulingPolicies;

    private readonly Dictionary<int, double> _actionTimers = new();
    private readonly Dictionary<int, WcsTask?> _lastCompletedTask = new();
    private readonly Dictionary<int, double> _currentTaskLoadedDist = new();
    private readonly Dictionary<int, double> _currentTaskEmptyDist = new();
    private readonly Dictionary<int, double> _currentTaskElapsed = new();
    private readonly Dictionary<int, ExceptionScenarioType> _pendingFaultInjection = new();

    private double _lastHistorySampleSec = -10.0;
    private double _lastCranePersistSec;
    private long _nextTempInventoryId = -1;

    public SchedulingPolicyType CurrentSchedulingPolicy { get; private set; } = SchedulingPolicyType.DualCommand;
    public double SpeedMultiplier { get; set; } = 2.0;
    public bool IsPaused { get; set; }

    public WcsSimulationEngine(
        WarehouseStateStore store,
        IWmsRepository repository,
        ILogWriter logger,
        WarehouseConfig config)
    {
        _store = store;
        _repository = repository;
        _logger = logger;
        _config = config;

        _schedulingPolicies = new Dictionary<SchedulingPolicyType, ISchedulingPolicy>
        {
            [SchedulingPolicyType.SingleCommand] = new SingleCommandSchedulingPolicy(),
            [SchedulingPolicyType.DualCommand] = new DualCommandSchedulingPolicy(),
            [SchedulingPolicyType.Aging] = new AgingSchedulingPolicy()
        };
    }

    public void SetSchedulingPolicy(SchedulingPolicyType policy)
    {
        if (CurrentSchedulingPolicy == policy) return;
        CurrentSchedulingPolicy = policy;
        _logger.Write(EventLogLevel.Policy, "WCS_POLICY", $"작업 스케줄링 정책 변경: {policy}");
    }

    /// <summary>
    /// 앱 재시작 시 SQLite에 남아있는 미완료 작업 및 크레인 상태 복구
    /// </summary>
    public void RecoverStateAfterRestart()
    {
        lock (_store.SyncRoot)
        {
            int recoveredTasks = 0;
            foreach (var crane in _store.Cranes.Values)
            {
                _actionTimers[crane.Aisle] = 0;
                _lastCompletedTask[crane.Aisle] = null;
                _currentTaskLoadedDist[crane.Aisle] = 0;
                _currentTaskEmptyDist[crane.Aisle] = 0;
                _currentTaskElapsed[crane.Aisle] = 0;

                if (!string.IsNullOrEmpty(crane.ActiveTaskId) &&
                    _store.Tasks.TryGetValue(crane.ActiveTaskId, out var activeTask) &&
                    activeTask.Status == WcsTaskStatus.Active)
                {
                    if (crane.State == CraneState.Fault) continue;
                    // 안전하게 재개하도록 MovingToPick/MovingToPlace 유지
                    if (crane.State == CraneState.Idle)
                    {
                        crane.State = CraneState.MovingToPick;
                        crane.TargetBay = activeTask.SourceBay;
                        crane.TargetLevel = activeTask.SourceLevel;
                    }
                    recoveredTasks++;
                }
            }

            long maxId = _store.Inventories.Keys.DefaultIfEmpty(0).Max();
            _nextTempInventoryId = -(maxId + 1);

            if (recoveredTasks > 0)
            {
                _logger.Write(EventLogLevel.Info, "WCS_RECOVERY",
                    $"SQLite로부터 미완료 작업 {recoveredTasks}건의 크레인 상태 복구 완료");
            }
        }
    }

    public void Step(double realDeltaSeconds)
    {
        if (IsPaused) return;
        Advance(realDeltaSeconds * SpeedMultiplier);
    }

    public void StepSingle(double simSeconds = 0.5)
    {
        Advance(simSeconds);
    }

    private void Advance(double dt)
    {
        if (dt <= 0) return;
        var now = DateTime.Now;

        lock (_store.SyncRoot)
        {
            _store.SimulationElapsedSeconds += dt;

            foreach (var crane in _store.Cranes.Values.OrderBy(c => c.Aisle))
            {
                crane.TotalElapsedSeconds += dt;
                if (crane.IsManualFault || crane.State == CraneState.Fault)
                    continue;

                if (crane.State != CraneState.Idle && crane.State != CraneState.MovingToHome)
                    crane.ActiveTimeSeconds += dt;

                TickCrane(crane, dt, now);
            }

            // 적재율 추이 샘플링 (5초 시뮬레이션 간격)
            if (_store.SimulationElapsedSeconds - _lastHistorySampleSec >= 5.0)
            {
                _lastHistorySampleSec = _store.SimulationElapsedSeconds;
                int total = Math.Max(1, _store.Locations.Count);
                int occ = _store.Locations.Values.Count(l => l.Status is LocationStatus.Occupied or LocationStatus.ReservedOut);
                _store.Comparison.OccupancyHistory.Add(new OccupancyPoint
                {
                    ElapsedSeconds = _store.SimulationElapsedSeconds,
                    OccupancyPercent = (occ * 100.0) / total
                });
                if (_store.Comparison.OccupancyHistory.Count > 60)
                    _store.Comparison.OccupancyHistory.RemoveAt(0);
            }

            // 크레인 상태 주기적 영속화 (2초 간격)
            if (_store.SimulationElapsedSeconds - _lastCranePersistSec >= 2.0)
            {
                _lastCranePersistSec = _store.SimulationElapsedSeconds;
                var snapshots = _store.Cranes.Values.Select(CloneCrane).ToList();
                _store.PersistFireAndForget(repo => repo.SaveCraneStatusesAsync(snapshots));
            }
        }
    }

    private void TickCrane(CraneStatus crane, double dt, DateTime now)
    {
        switch (crane.State)
        {
            case CraneState.Idle:
                TryDispatchNextTask(crane, now);
                break;

            case CraneState.MovingToPick:
            {
                var (nb, nl, dist, arrived) = Kinematics.StepTowards(
                    crane.CurrentBay, crane.CurrentLevel,
                    crane.TargetBay, crane.TargetLevel,
                    _config.BayPitchM, _config.LevelPitchM,
                    crane.SpeedX, crane.SpeedY, dt);

                crane.CurrentBay = nb;
                crane.CurrentLevel = nl;
                crane.CumulativeTravelDistanceM += dist;
                crane.CumulativeEmptyDistanceM += dist;
                _currentTaskEmptyDist[crane.Aisle] = _currentTaskEmptyDist.GetValueOrDefault(crane.Aisle) + dist;
                _currentTaskElapsed[crane.Aisle] = _currentTaskElapsed.GetValueOrDefault(crane.Aisle) + dt;

                if (arrived)
                {
                    crane.State = CraneState.Picking;
                    _actionTimers[crane.Aisle] = _config.ForkPickSeconds;
                }
                break;
            }

            case CraneState.Picking:
            {
                _currentTaskElapsed[crane.Aisle] = _currentTaskElapsed.GetValueOrDefault(crane.Aisle) + dt;
                _actionTimers[crane.Aisle] = _actionTimers.GetValueOrDefault(crane.Aisle) - dt;
                if (_actionTimers[crane.Aisle] <= 0)
                {
                    var task = GetActiveTask(crane);
                    if (task is null)
                    {
                        crane.State = CraneState.Idle;
                        crane.ActiveTaskId = null;
                        return;
                    }

                    // 공출고 예외 주입 확인
                    if (_pendingFaultInjection.TryGetValue(crane.Aisle, out var exType) &&
                        exType == ExceptionScenarioType.EmptyRetrieval &&
                        task.TaskType == WcsTaskType.Outbound)
                    {
                        _pendingFaultInjection.Remove(crane.Aisle);
                        TriggerTaskException(crane, task, ExceptionScenarioType.EmptyRetrieval,
                            $"공출고(Empty Retrieval) 감지: {task.SourceLocationId}에 화물이 존재하지 않습니다.");
                        return;
                    }

                    crane.HasLoad = true;
                    crane.CarryingSkuCode = task.SkuCode;
                    crane.TargetBay = task.DestBay;
                    crane.TargetLevel = task.DestLevel;
                    crane.State = CraneState.MovingToPlace;
                }
                break;
            }

            case CraneState.MovingToPlace:
            {
                var (nb, nl, dist, arrived) = Kinematics.StepTowards(
                    crane.CurrentBay, crane.CurrentLevel,
                    crane.TargetBay, crane.TargetLevel,
                    _config.BayPitchM, _config.LevelPitchM,
                    crane.SpeedX, crane.SpeedY, dt);

                crane.CurrentBay = nb;
                crane.CurrentLevel = nl;
                crane.CumulativeTravelDistanceM += dist;
                _currentTaskLoadedDist[crane.Aisle] = _currentTaskLoadedDist.GetValueOrDefault(crane.Aisle) + dist;
                _currentTaskElapsed[crane.Aisle] = _currentTaskElapsed.GetValueOrDefault(crane.Aisle) + dt;

                if (arrived)
                {
                    crane.State = CraneState.Placing;
                    _actionTimers[crane.Aisle] = _config.ForkPlaceSeconds;
                }
                break;
            }

            case CraneState.Placing:
            {
                _currentTaskElapsed[crane.Aisle] = _currentTaskElapsed.GetValueOrDefault(crane.Aisle) + dt;
                _actionTimers[crane.Aisle] = _actionTimers.GetValueOrDefault(crane.Aisle) - dt;
                if (_actionTimers[crane.Aisle] <= 0)
                {
                    var task = GetActiveTask(crane);
                    if (task is null)
                    {
                        crane.HasLoad = false;
                        crane.CarryingSkuCode = null;
                        crane.State = CraneState.Idle;
                        return;
                    }

                    // 이중입고 예외 주입 확인
                    if (_pendingFaultInjection.TryGetValue(crane.Aisle, out var exType) &&
                        exType == ExceptionScenarioType.DoubleStorage &&
                        task.TaskType == WcsTaskType.Inbound)
                    {
                        _pendingFaultInjection.Remove(crane.Aisle);
                        TriggerTaskException(crane, task, ExceptionScenarioType.DoubleStorage,
                            $"이중입고(Double Storage) 인터록 정지: {task.DestLocationId}에 기존 화물이 감지되었습니다.");
                        return;
                    }

                    CompleteTask(crane, task, now);
                }
                break;
            }

            case CraneState.MovingToHome:
            {
                var (nb, nl, dist, arrived) = Kinematics.StepTowards(
                    crane.CurrentBay, crane.CurrentLevel,
                    _config.InboundPortBay, _config.InboundPortLevel,
                    _config.BayPitchM, _config.LevelPitchM,
                    crane.SpeedX, crane.SpeedY, dt);

                crane.CurrentBay = nb;
                crane.CurrentLevel = nl;
                crane.CumulativeTravelDistanceM += dist;
                crane.CumulativeEmptyDistanceM += dist;

                if (arrived)
                {
                    crane.State = CraneState.Idle;
                }
                break;
            }
        }
    }

    private void TryDispatchNextTask(CraneStatus crane, DateTime now, WcsTask? justCompleted = null)
    {
        var queued = _store.Tasks.Values
            .Where(t => t.Aisle == crane.Aisle && t.Status == WcsTaskStatus.Queued)
            .ToList();

        if (queued.Count == 0)
        {
            if (justCompleted is not null && CurrentSchedulingPolicy == SchedulingPolicyType.SingleCommand)
            {
                crane.TargetBay = _config.InboundPortBay;
                crane.TargetLevel = _config.InboundPortLevel;
                crane.State = CraneState.MovingToHome;
            }
            return;
        }

        var policy = _schedulingPolicies[CurrentSchedulingPolicy];
        var next = policy.SelectNextTask(crane, queued, _config, justCompleted, now);
        if (next is null) return;

        next.Status = WcsTaskStatus.Active;
        next.StartedAt = now;
        next.SchedulingPolicy = CurrentSchedulingPolicy;

        if (_store.Orders.TryGetValue(next.OrderId, out var ord))
        {
            ord.Status = OrderStatus.InProgress;
            _store.PersistFireAndForget(repo => repo.UpdateOrderAsync(ord));
        }

        crane.ActiveTaskId = next.TaskId;
        crane.TargetBay = next.SourceBay;
        crane.TargetLevel = next.SourceLevel;
        crane.State = CraneState.MovingToPick;

        _currentTaskLoadedDist[crane.Aisle] = 0;
        _currentTaskEmptyDist[crane.Aisle] = 0;
        _currentTaskElapsed[crane.Aisle] = 0;

        _store.PersistFireAndForget(async repo =>
        {
            await repo.UpdateTaskAsync(next);
            await repo.UpdateCraneStatusAsync(CloneCrane(crane));
        });

        string dcTag = next.IsDualCommandPair ? " [DC연속]" : "";
        _logger.Write(EventLogLevel.Info, crane.CraneId,
            $"작업 시작{dcTag}: {next.TaskType} {next.SkuCode} ({next.SourceLocationId} → {next.DestLocationId})",
            crane.Aisle);
    }

    private void CompleteTask(CraneStatus crane, WcsTask task, DateTime now)
    {
        task.Status = WcsTaskStatus.Completed;
        task.CompletedAt = now;
        task.LoadedTravelDistanceM = _currentTaskLoadedDist.GetValueOrDefault(crane.Aisle);
        task.EmptyTravelDistanceM = _currentTaskEmptyDist.GetValueOrDefault(crane.Aisle);
        task.ExecutionSeconds = _currentTaskElapsed.GetValueOrDefault(crane.Aisle);

        crane.HasLoad = false;
        crane.CarryingSkuCode = null;
        crane.ActiveTaskId = null;
        crane.CompletedTaskCount++;

        _store.RecordTaskCompletionMetrics(task);

        // 재고 및 로케이션 반영
        if (task.TaskType == WcsTaskType.Inbound &&
            _store.Locations.TryGetValue(task.DestLocationId, out var destLoc))
        {
            destLoc.Status = LocationStatus.Occupied;
            destLoc.UpdatedAt = now;

            var inv = new Inventory
            {
                LocationId = destLoc.LocationId,
                SkuCode = task.SkuCode,
                Quantity = task.Quantity,
                LotNo = task.LotNo ?? $"LOT-{now:yyMMdd}-999",
                ExpiryDate = task.ExpiryDate ?? now.AddDays(180),
                InboundDate = now,
                WeightKg = 250 + task.Quantity * 2.5,
                UpdatedAt = now
            };

            long tempId = _nextTempInventoryId--;
            inv.InventoryId = tempId;
            _store.Inventories[tempId] = inv;

            _store.PersistFireAndForget(async repo =>
            {
                await repo.UpdateLocationAsync(destLoc);
                var dbInv = new Inventory
                {
                    LocationId = inv.LocationId,
                    SkuCode = inv.SkuCode,
                    Quantity = inv.Quantity,
                    LotNo = inv.LotNo,
                    ExpiryDate = inv.ExpiryDate,
                    InboundDate = inv.InboundDate,
                    WeightKg = inv.WeightKg,
                    UpdatedAt = inv.UpdatedAt
                };
                await repo.AddInventoryAsync(dbInv);
                lock (_store.SyncRoot)
                {
                    if (_store.Inventories.Remove(tempId))
                        _store.Inventories[dbInv.InventoryId] = dbInv;
                }
            });
        }
        else if (task.TaskType == WcsTaskType.Outbound &&
                 _store.Locations.TryGetValue(task.SourceLocationId, out var srcLoc))
        {
            var inv = _store.Inventories.Values.FirstOrDefault(i => i.LocationId == srcLoc.LocationId);
            if (inv is not null)
            {
                if (inv.Quantity <= task.Quantity)
                {
                    _store.Inventories.Remove(inv.InventoryId);
                    srcLoc.Status = LocationStatus.Empty;
                    srcLoc.UpdatedAt = now;
                    long delId = inv.InventoryId;
                    _store.PersistFireAndForget(async repo =>
                    {
                        if (delId > 0) await repo.DeleteInventoryAsync(delId);
                        await repo.UpdateLocationAsync(srcLoc);
                    });
                }
                else
                {
                    inv.Quantity -= task.Quantity;
                    inv.UpdatedAt = now;
                    srcLoc.Status = LocationStatus.Occupied;
                    srcLoc.UpdatedAt = now;
                    _store.PersistFireAndForget(async repo =>
                    {
                        if (inv.InventoryId > 0) await repo.UpdateInventoryAsync(inv);
                        await repo.UpdateLocationAsync(srcLoc);
                    });
                }
            }
            else
            {
                srcLoc.Status = LocationStatus.Empty;
                _store.PersistFireAndForget(repo => repo.UpdateLocationAsync(srcLoc));
            }
        }

        if (_store.Orders.TryGetValue(task.OrderId, out var ord))
        {
            ord.Status = OrderStatus.Completed;
            ord.CompletedAt = now;
            _store.PersistFireAndForget(repo => repo.UpdateOrderAsync(ord));
        }

        _store.PersistFireAndForget(async repo =>
        {
            await repo.UpdateTaskAsync(task);
            await repo.UpdateCraneStatusAsync(CloneCrane(crane));
        });

        _lastCompletedTask[crane.Aisle] = task;
        _logger.Write(EventLogLevel.Info, crane.CraneId,
            $"작업 완료: {task.TaskId} ({task.ExecutionSeconds:F1}s, 이동 {task.TotalTravelDistanceM:F1}m, 공차 {task.EmptyTravelDistanceM:F1}m)",
            crane.Aisle);

        // 정책에 따라 연속 작업(DC) 또는 원점 복귀(SC)
        if (CurrentSchedulingPolicy == SchedulingPolicyType.DualCommand && task.TaskType == WcsTaskType.Inbound)
        {
            crane.State = CraneState.Idle;
            TryDispatchNextTask(crane, now, task);
        }
        else if (CurrentSchedulingPolicy == SchedulingPolicyType.SingleCommand)
        {
            crane.TargetBay = _config.InboundPortBay;
            crane.TargetLevel = _config.InboundPortLevel;
            crane.State = CraneState.MovingToHome;
        }
        else
        {
            crane.State = CraneState.Idle;
            TryDispatchNextTask(crane, now, task);
        }
    }

    private void TriggerTaskException(CraneStatus crane, WcsTask task, ExceptionScenarioType type, string message)
    {
        task.Status = WcsTaskStatus.Error;
        task.ExceptionType = type;
        task.ErrorMessage = message;

        crane.State = CraneState.Fault;
        crane.AlarmMessage = message;

        string faultLocId = type == ExceptionScenarioType.DoubleStorage ? task.DestLocationId : task.SourceLocationId;
        if (_store.Locations.TryGetValue(faultLocId, out var loc))
        {
            loc.Status = LocationStatus.Fault;
            loc.Note = type.ToString();
            _store.PersistFireAndForget(repo => repo.UpdateLocationAsync(loc));
        }

        if (_store.Orders.TryGetValue(task.OrderId, out var ord))
        {
            ord.Status = OrderStatus.Failed;
            ord.ErrorMessage = message;
            _store.PersistFireAndForget(repo => repo.UpdateOrderAsync(ord));
        }

        _store.PersistFireAndForget(async repo =>
        {
            await repo.UpdateTaskAsync(task);
            await repo.UpdateCraneStatusAsync(CloneCrane(crane));
        });

        _logger.Write(EventLogLevel.Alarm, crane.CraneId, message, crane.Aisle);
    }

    public void ToggleCraneFault(int aisle)
    {
        lock (_store.SyncRoot)
        {
            if (!_store.Cranes.TryGetValue(aisle, out var crane)) return;

            if (crane.IsManualFault || crane.State == CraneState.Fault)
            {
                crane.IsManualFault = false;
                crane.AlarmMessage = null;
                crane.State = string.IsNullOrEmpty(crane.ActiveTaskId)
                    ? CraneState.Idle
                    : (crane.HasLoad ? CraneState.MovingToPlace : CraneState.MovingToPick);

                _logger.Write(EventLogLevel.Info, crane.CraneId, "크레인 알람 해제 및 정상 복귀", aisle);
            }
            else
            {
                crane.IsManualFault = true;
                crane.State = CraneState.Fault;
                crane.AlarmMessage = "수동 장애(Fault) 주입됨 — 점검 필요";
                _logger.Write(EventLogLevel.Alarm, crane.CraneId, crane.AlarmMessage, aisle);
            }

            _store.PersistFireAndForget(repo => repo.UpdateCraneStatusAsync(CloneCrane(crane)));
        }
    }

    public string InjectExceptionScenario(int aisle, ExceptionScenarioType scenario)
    {
        lock (_store.SyncRoot)
        {
            if (!_store.Cranes.TryGetValue(aisle, out var crane))
                return "크레인을 찾을 수 없습니다.";

            _pendingFaultInjection[aisle] = scenario;
            string label = scenario == ExceptionScenarioType.DoubleStorage ? "이중입고(Double Storage)" : "공출고(Empty Retrieval)";
            _logger.Write(EventLogLevel.Warning, crane.CraneId,
                $"예외 시나리오 예약됨: 다음 해당 작업 시 {label} 발생", aisle);
            return $"{crane.CraneId}: {label} 시나리오 예약 완료";
        }
    }

    public (bool Success, string Message) RecoverErrorTask(string taskId, RecoveryAction action)
    {
        lock (_store.SyncRoot)
        {
            if (!_store.Tasks.TryGetValue(taskId, out var task))
                return (false, "작업을 찾을 수 없습니다.");

            if (task.Status != WcsTaskStatus.Error)
                return (false, "에러 상태의 작업만 복구할 수 있습니다.");

            if (!_store.Cranes.TryGetValue(task.Aisle, out var crane))
                return (false, "크레인을 찾을 수 없습니다.");

            string faultLocId = task.ExceptionType == ExceptionScenarioType.DoubleStorage ? task.DestLocationId : task.SourceLocationId;
            if (_store.Locations.TryGetValue(faultLocId, out var oldLoc))
            {
                oldLoc.Status = action == RecoveryAction.ForceComplete
                    ? (task.TaskType == WcsTaskType.Inbound ? LocationStatus.Occupied : LocationStatus.Empty)
                    : LocationStatus.Blocked;
                oldLoc.Note = action == RecoveryAction.ForceComplete ? null : $"복구 후 점검({task.ExceptionType})";
                _store.PersistFireAndForget(repo => repo.UpdateLocationAsync(oldLoc));
            }

            switch (action)
            {
                case RecoveryAction.Reallocate:
                    if (task.TaskType == WcsTaskType.Inbound)
                    {
                        var newCell = _store.Locations.Values
                            .Where(l => l.Aisle == task.Aisle && l.Status == LocationStatus.Empty)
                            .OrderBy(l => Kinematics.CalculateTravelTime(crane.CurrentBay, crane.CurrentLevel, l.Bay, l.Level, _config))
                            .FirstOrDefault();
                        if (newCell is null)
                            return (false, "재할당 가능한 빈 셀이 없습니다.");

                        newCell.Status = LocationStatus.ReservedIn;
                        task.DestLocationId = newCell.LocationId;
                        task.DestBay = newCell.Bay;
                        task.DestLevel = newCell.Level;
                        task.Status = WcsTaskStatus.Active;
                        task.ExceptionType = ExceptionScenarioType.None;
                        task.ErrorMessage = null;
                        crane.State = CraneState.MovingToPlace;
                        crane.TargetBay = newCell.Bay;
                        crane.TargetLevel = newCell.Level;
                        crane.AlarmMessage = null;
                        crane.IsManualFault = false;
                        _store.PersistFireAndForget(repo => repo.UpdateLocationAsync(newCell));
                    }
                    else
                    {
                        // 공출고 재할당: 동일 SKU 다른 셀 탐색
                        var altInv = _store.Inventories.Values
                            .FirstOrDefault(i => i.SkuCode == task.SkuCode && i.LocationId != faultLocId
                                                 && _store.Locations.TryGetValue(i.LocationId, out var l)
                                                 && l.Aisle == task.Aisle && l.Status == LocationStatus.Occupied);
                        if (altInv is null || !_store.Locations.TryGetValue(altInv.LocationId, out var altLoc))
                            return (false, "동일 동 내 대체 재고를 찾지 못했습니다.");

                        altLoc.Status = LocationStatus.ReservedOut;
                        task.SourceLocationId = altLoc.LocationId;
                        task.SourceBay = altLoc.Bay;
                        task.SourceLevel = altLoc.Level;
                        task.Status = WcsTaskStatus.Active;
                        task.ExceptionType = ExceptionScenarioType.None;
                        task.ErrorMessage = null;
                        crane.HasLoad = false;
                        crane.CarryingSkuCode = null;
                        crane.State = CraneState.MovingToPick;
                        crane.TargetBay = altLoc.Bay;
                        crane.TargetLevel = altLoc.Level;
                        crane.AlarmMessage = null;
                        crane.IsManualFault = false;
                        _store.PersistFireAndForget(repo => repo.UpdateLocationAsync(altLoc));
                    }
                    _logger.Write(EventLogLevel.Info, crane.CraneId, $"예외 복구(재할당): {task.TaskId}", task.Aisle);
                    break;

                case RecoveryAction.Cancel:
                    task.Status = WcsTaskStatus.Cancelled;
                    crane.HasLoad = false;
                    crane.CarryingSkuCode = null;
                    crane.ActiveTaskId = null;
                    crane.State = CraneState.Idle;
                    crane.AlarmMessage = null;
                    crane.IsManualFault = false;
                    if (_store.Orders.TryGetValue(task.OrderId, out var ord))
                    {
                        ord.Status = OrderStatus.Cancelled;
                        _store.PersistFireAndForget(repo => repo.UpdateOrderAsync(ord));
                    }
                    _logger.Write(EventLogLevel.Warning, crane.CraneId, $"예외 복구(작업취소): {task.TaskId}", task.Aisle);
                    break;

                case RecoveryAction.ForceComplete:
                    crane.AlarmMessage = null;
                    crane.IsManualFault = false;
                    task.ExceptionType = ExceptionScenarioType.None;
                    task.ErrorMessage = null;
                    CompleteTask(crane, task, DateTime.Now);
                    _logger.Write(EventLogLevel.Warning, crane.CraneId, $"예외 복구(강제완료): {task.TaskId}", task.Aisle);
                    return (true, $"강제완료 처리됨: {task.TaskId}");
            }

            _store.PersistFireAndForget(async repo =>
            {
                await repo.UpdateTaskAsync(task);
                await repo.UpdateCraneStatusAsync(CloneCrane(crane));
            });

            return (true, $"복구({action}) 완료: {task.TaskId}");
        }
    }

    public SimulationSnapshot CaptureSnapshot()
    {
        lock (_store.SyncRoot)
        {
            var invByLoc = _store.Inventories.Values
                .GroupBy(i => i.LocationId)
                .ToDictionary(g => g.Key, g => g.First());

            var cells = _store.Locations.Values.Select(l =>
            {
                invByLoc.TryGetValue(l.LocationId, out var inv);
                ItemMaster? item = null;
                if (inv is not null) _store.Items.TryGetValue(inv.SkuCode, out item);

                return new CellRenderInfo
                {
                    LocationId = l.LocationId,
                    Aisle = l.Aisle,
                    Side = l.Side,
                    Bay = l.Bay,
                    Level = l.Level,
                    Depth = l.Depth,
                    Status = l.Status,
                    SkuCode = inv?.SkuCode,
                    ItemName = item?.ItemName,
                    AbcClass = item?.AbcClass,
                    Quantity = inv?.Quantity ?? 0,
                    LotNo = inv?.LotNo,
                    InboundDate = inv?.InboundDate,
                    ExpiryDate = inv?.ExpiryDate,
                    WeightKg = inv?.WeightKg ?? 0,
                    Note = l.Note
                };
            }).ToList();

            var completedTasks = _store.Tasks.Values.Where(t => t.Status == WcsTaskStatus.Completed).ToList();
            double elapsedHours = Math.Max(_store.SimulationElapsedSeconds / 3600.0, 1.0 / 3600.0);

            var kpi = new DashboardKpi
            {
                TotalCells = _store.Locations.Count,
                OccupiedCells = _store.Locations.Values.Count(l => l.Status is LocationStatus.Occupied or LocationStatus.ReservedOut),
                ReservedCells = _store.Locations.Values.Count(l => l.Status is LocationStatus.ReservedIn or LocationStatus.ReservedOut),
                BlockedCells = _store.Locations.Values.Count(l => l.Status == LocationStatus.Blocked),
                PendingOrders = _store.Orders.Values.Count(o => o.Status is OrderStatus.Pending or OrderStatus.Assigned or OrderStatus.InProgress),
                QueuedTasks = _store.Tasks.Values.Count(t => t.Status is WcsTaskStatus.Queued or WcsTaskStatus.Active),
                CompletedTasks = completedTasks.Count,
                ThroughputPerHour = completedTasks.Count / elapsedHours,
                AverageTaskSeconds = completedTasks.Count == 0 ? 0 : completedTasks.Average(t => t.ExecutionSeconds),
                AlarmCount = _store.Cranes.Values.Count(c => c.State == CraneState.Fault) + _store.Tasks.Values.Count(t => t.Status == WcsTaskStatus.Error),
                SimulationElapsedSeconds = _store.SimulationElapsedSeconds
            };

            var cranes = _store.Cranes.Values.OrderBy(c => c.Aisle).Select(c => new CraneSnapshot
            {
                CraneId = c.CraneId,
                Aisle = c.Aisle,
                State = c.State,
                CurrentBay = c.CurrentBay,
                CurrentLevel = c.CurrentLevel,
                TargetBay = c.TargetBay,
                TargetLevel = c.TargetLevel,
                HasLoad = c.HasLoad,
                CarryingSkuCode = c.CarryingSkuCode,
                ActiveTaskId = c.ActiveTaskId,
                IsManualFault = c.IsManualFault,
                AlarmMessage = c.AlarmMessage,
                UtilizationPercent = c.UtilizationPercent,
                CumulativeTravelDistanceM = c.CumulativeTravelDistanceM,
                CumulativeEmptyDistanceM = c.CumulativeEmptyDistanceM,
                CompletedTaskCount = c.CompletedTaskCount
            }).ToList();

            var aisleBalances = _store.Locations.Values
                .GroupBy(l => l.Aisle)
                .OrderBy(g => g.Key)
                .Select(g => new AisleBalanceInfo
                {
                    Aisle = g.Key,
                    TotalCells = g.Count(),
                    OccupiedCells = g.Count(l => l.Status is LocationStatus.Occupied or LocationStatus.ReservedOut),
                    ReservedInCells = g.Count(l => l.Status == LocationStatus.ReservedIn)
                }).ToList();

            var comp = new AlgorithmComparisonStats
            {
                SingleCommand = CloneBucket(_store.Comparison.SingleCommand),
                DualCommand = CloneBucket(_store.Comparison.DualCommand),
                Aging = CloneBucket(_store.Comparison.Aging),
                AisleBalances = aisleBalances,
                OccupancyHistory = _store.Comparison.OccupancyHistory.ToList()
            };

            return new SimulationSnapshot
            {
                Kpi = kpi,
                Cranes = cranes,
                Cells = cells,
                Comparison = comp
            };
        }
    }

    public List<WcsTask> GetRecentTasks(int maxCount = 200)
    {
        lock (_store.SyncRoot)
        {
            return _store.Tasks.Values
                .OrderBy(t => t.Status == WcsTaskStatus.Error ? 0 : (t.Status == WcsTaskStatus.Active ? 1 : (t.Status == WcsTaskStatus.Queued ? 2 : 3)))
                .ThenByDescending(t => t.CreatedAt)
                .Take(maxCount)
                .ToList();
        }
    }

    private WcsTask? GetActiveTask(CraneStatus crane)
    {
        if (string.IsNullOrEmpty(crane.ActiveTaskId)) return null;
        return _store.Tasks.GetValueOrDefault(crane.ActiveTaskId);
    }

    private static CraneStatus CloneCrane(CraneStatus c) => new()
    {
        CraneId = c.CraneId,
        Aisle = c.Aisle,
        State = c.State,
        CurrentBay = c.CurrentBay,
        CurrentLevel = c.CurrentLevel,
        TargetBay = c.TargetBay,
        TargetLevel = c.TargetLevel,
        HasLoad = c.HasLoad,
        CarryingSkuCode = c.CarryingSkuCode,
        ActiveTaskId = c.ActiveTaskId,
        IsManualFault = c.IsManualFault,
        AlarmMessage = c.AlarmMessage,
        SpeedX = c.SpeedX,
        SpeedY = c.SpeedY,
        CumulativeTravelDistanceM = c.CumulativeTravelDistanceM,
        CumulativeEmptyDistanceM = c.CumulativeEmptyDistanceM,
        ActiveTimeSeconds = c.ActiveTimeSeconds,
        TotalElapsedSeconds = c.TotalElapsedSeconds,
        CompletedTaskCount = c.CompletedTaskCount,
        UpdatedAt = DateTime.Now
    };

    private static PolicyMetricsBucket CloneBucket(PolicyMetricsBucket b) => new()
    {
        PolicyName = b.PolicyName,
        CompletedCount = b.CompletedCount,
        TotalExecutionSeconds = b.TotalExecutionSeconds,
        TotalTravelDistanceM = b.TotalTravelDistanceM,
        EmptyTravelDistanceM = b.EmptyTravelDistanceM,
        DualCommandChainedCount = b.DualCommandChainedCount
    };
}
