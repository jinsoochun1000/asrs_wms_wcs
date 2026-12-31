using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Simulator;

/// <summary>
/// 속도 곡선과 포크 동작 시간에 따라 움직이는 가상 스태커 크레인. 인터록(7.3)은 명령을 받을 때 검사한다.
/// 자동 작업의 이동·적재가 끝나면 다음 명령이 올 때까지 상태를 유지하고, 작업이 끝나거나 작업과 무관한 명령이 끝나면 Idle이 된다.
/// </summary>
public sealed class VirtualCrane(
    int craneNo, CraneSpec spec, WarehouseLayout layout, VirtualWarehouse warehouse, ISimulationClock clock) : ICraneDriver
{
    // 정상 동작 시간보다 이만큼 더 걸리면 포크 이상으로 본다.
    private const double ForkTimeoutMarginSeconds = 5;

    // 포크 이상을 일으킬 때 포크가 걸리는 위치
    private const double JammedForkExtension = 0.5;

    private readonly TravelTimeCalculator _travelTime = new(spec, layout);
    private readonly Lock _lock = new();
    private readonly List<CraneEvent> _raised = [];

    private CraneMode _mode = CraneMode.Auto;
    private CraneState _state = CraneState.Idle;
    private CranePosition _position = CranePosition.Station;
    private TravelMotion? _travel;
    private double _forkExtension;
    private ForkMotion? _fork;
    private RackSide _forkSide;
    private Cargo? _cargo;
    private CraneCommand? _command;
    private IDisposable? _pendingStep;
    private int _stepVersion;
    private double _travelDistance;
    private string? _nextFault;
    private bool _isRecovering;
    private CraneCommandResult? _lastResult;

    // 통신이 끊긴 동안 밖에서 보이는 마지막 상태. 연결돼 있으면 null.
    private CraneStatus? _lastReported;

    public event EventHandler<CraneEvent>? EventRaised;

    public int CraneNo => craneNo;

    public CraneStatus GetStatus()
    {
        lock (_lock)
        {
            return _lastReported ?? CreateStatus();
        }
    }

    public Task<CommandAck> SendAsync(CraneCommand command, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string? rejectReason = null;
        Apply(() =>
        {
            EnsureConnected();
            rejectReason = GetRejectReason(command);
            if (rejectReason is null)
            {
                Start(command);
            }
        });
        return Task.FromResult(new CommandAck(command.CommandId, rejectReason is null, rejectReason));
    }

    public Task<ModeChangeResult> ChangeModeAsync(CraneMode mode, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string? rejectReason = null;
        Apply(() =>
        {
            EnsureConnected();
            if (_command is not null || _isRecovering)
            {
                rejectReason = "동작 중에는 모드를 바꿀 수 없습니다.";
            }
            else if (_mode != mode)
            {
                _mode = mode;
                Raise(CraneEventType.StateChanged);
            }
        });
        return Task.FromResult(new ModeChangeResult(rejectReason is null, rejectReason));
    }

    public Task StopAsync(CancellationToken ct)
    {
        Apply(() =>
        {
            if (_state != CraneState.EStop || _isRecovering)
            {
                HaltWhereItIs();
                ChangeState(CraneState.EStop);
                _command = null;
            }
        });
        return Task.CompletedTask;
    }

    public Task ResetAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Apply(() =>
        {
            EnsureConnected();
            if (_state is not (CraneState.Fault or CraneState.EStop) || _isRecovering)
            {
                return;
            }

            if (_forkExtension == 0)
            {
                ChangeState(CraneState.Idle);
                return;
            }

            _isRecovering = true;
            MoveFork(0, _forkExtension * spec.ForkRetractSeconds);
            ScheduleStep(_forkExtension * spec.ForkRetractSeconds, () =>
            {
                FinishFork();
                _isRecovering = false;
                ChangeState(CraneState.Idle);
            });
        });
        return Task.CompletedTask;
    }

    /// <summary>프로그램을 다시 시작할 때 저장된 값으로 맞춘다. 첫 명령을 보내기 전에만 부른다.</summary>
    /// <param name="state">이상이나 비상정지로 멈춘 상태는 다시 시작해도 풀리지 않는다. 동작 중이었으면 Idle을 넘긴다.</param>
    public void Restore(CraneMode mode, CranePosition position, Cargo? cargo, CraneState state = CraneState.Idle)
    {
        lock (_lock)
        {
            if (_command is not null || _state != CraneState.Idle)
            {
                throw new InvalidOperationException($"크레인 {craneNo}호기가 이미 동작 중이라 상태를 복원할 수 없습니다.");
            }

            (_mode, _position, _cargo, _state) = (mode, position, cargo, state);
        }
    }

    /// <summary>다음 포크 동작이 중간에 걸려 시간 초과(E201)가 나게 한다.</summary>
    public void FailNextForkOperation() => FailNextOperation(CraneAlarmCodes.ForkTimeout);

    /// <summary>해당하는 다음 포크 동작에서 이상이 나게 한다. 이중입고는 셀 하역, 공출고는 셀 적재, 과중량은 입고대 적재에서 난다.</summary>
    public void FailNextOperation(string alarmCode)
    {
        lock (_lock)
        {
            _nextFault = alarmCode;
        }
    }

    /// <summary>통신을 끊는다. 크레인은 받은 명령을 끝까지 하지만 밖에서는 알 수 없다.</summary>
    public void Disconnect()
    {
        lock (_lock)
        {
            _lastReported ??= CreateStatus();
        }
    }

    public void Reconnect()
    {
        lock (_lock)
        {
            _lastReported = null;
        }
    }

    /// <summary>작업자가 크레인에 실린 화물을 내린다. 다른 화물이거나 비어 있으면 아무 일도 하지 않는다.</summary>
    public void TakeCargoByHand(string lpn)
    {
        lock (_lock)
        {
            if (_cargo?.Lpn != lpn)
            {
                return;
            }

            if (_command is not null)
            {
                throw new InvalidOperationException($"크레인 {craneNo}호기가 동작 중이라 화물을 내릴 수 없습니다.");
            }

            _cargo = null;
        }
    }

    private void EnsureConnected()
    {
        if (_lastReported is not null)
        {
            throw new CraneUnreachableException(craneNo);
        }
    }

    private string? GetRejectReason(CraneCommand command)
    {
        var isForkCommand = command.Type is CraneCommandType.Load or CraneCommandType.Unload;

        if (_mode == CraneMode.Offline)
        {
            return "크레인이 Offline 모드입니다.";
        }

        if (!isForkCommand && (_fork is not null || _forkExtension > 0))
        {
            return "포크가 중앙에 있지 않아 이동할 수 없습니다.";
        }

        if (_state is CraneState.Fault or CraneState.EStop)
        {
            return $"크레인이 {_state} 상태입니다. 먼저 리셋하세요.";
        }

        if (isForkCommand && _travel is not null)
        {
            return "이동 중에는 포크를 움직일 수 없습니다.";
        }

        if (_command is not null)
        {
            return "이미 다른 명령을 실행 중입니다.";
        }

        if (!command.IsManual && _mode != CraneMode.Auto)
        {
            return "Auto 모드가 아니어서 자동 명령을 실행할 수 없습니다.";
        }

        if (command.IsManual && _mode != CraneMode.Manual)
        {
            return "수동 명령은 Manual 모드에서만 실행할 수 있습니다.";
        }

        return command.Type switch
        {
            CraneCommandType.Home => null,
            CraneCommandType.Move => IsReachable(command.Bay, command.Level) ? null : $"{command.Bay}칸 {command.Level}층은 없는 위치입니다.",
            CraneCommandType.Load => GetForkRejectReason(command) ?? GetLoadRejectReason(command),
            CraneCommandType.Unload => GetForkRejectReason(command) ?? GetUnloadRejectReason(command),
            _ => throw new ArgumentOutOfRangeException(nameof(command), command.Type, null),
        };
    }

    private string? GetForkRejectReason(CraneCommand command)
    {
        if (_position != new CranePosition(command.Bay, command.Level))
        {
            return $"크레인이 {command.Bay}칸 {command.Level}층에 있지 않습니다.";
        }

        return (int)command.Side < layout.Sides ? null : "설치되지 않은 랙 면입니다.";
    }

    private string? GetLoadRejectReason(CraneCommand command)
    {
        if (_cargo is not null)
        {
            return $"이미 화물 {_cargo.Lpn}을(를) 싣고 있습니다.";
        }

        return IsStation(command) && warehouse.GetInbound(craneNo).Count == 0 ? "입고대에 화물이 없습니다." : null;
    }

    private string? GetUnloadRejectReason(CraneCommand command)
    {
        if (_cargo is null)
        {
            return "내릴 화물이 없습니다.";
        }

        return IsStation(command) && warehouse.IsOutboundFull(craneNo) ? "출고대 버퍼가 가득 찼습니다." : null;
    }

    private bool IsReachable(int bay, int level) =>
        new CranePosition(bay, level) == CranePosition.Station
        || (bay >= 1 && bay <= layout.Bays && level >= 1 && level <= layout.Levels);

    private static bool IsStation(CraneCommand command) => new CranePosition(command.Bay, command.Level) == CranePosition.Station;

    private void Start(CraneCommand command)
    {
        _command = command;
        switch (command.Type)
        {
            case CraneCommandType.Move:
                StartTravel(new CranePosition(command.Bay, command.Level));
                break;
            case CraneCommandType.Home:
                StartTravel(CranePosition.Station);
                break;
            case CraneCommandType.Load:
            case CraneCommandType.Unload:
                StartFork(command);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(command), command.Type, null);
        }
    }

    private void StartTravel(CranePosition target)
    {
        _travel = new TravelMotion(
            clock.UtcNow, _position, target,
            _travelTime.GetHorizontalMotion(_position.Bay, target.Bay),
            _travelTime.GetVerticalMotion(_position.Level, target.Level));
        ChangeState(_cargo is null ? CraneState.MovingToSource : CraneState.MovingToDest);

        ScheduleStep(_travelTime.GetTravelSeconds(_position, target), () =>
        {
            _travelDistance += _travel.Horizontal.Distance;
            _position = target;
            _travel = null;
            Complete();
        });
    }

    private void StartFork(CraneCommand command)
    {
        _forkSide = command.Side;
        ChangeState(command.Type == CraneCommandType.Load ? CraneState.Loading : CraneState.Unloading);

        if (_nextFault == CraneAlarmCodes.ForkTimeout)
        {
            _nextFault = null;
            MoveFork(JammedForkExtension, spec.ForkExtendSeconds * JammedForkExtension);
            ScheduleStep(spec.ForkExtendSeconds + ForkTimeoutMarginSeconds, () =>
            {
                FinishFork();
                ChangeState(CraneState.Fault);
                Finish(CraneEventType.FaultOccurred, CraneAlarmCodes.ForkTimeout);
            });
            return;
        }

        MoveFork(1, spec.ForkExtendSeconds);
        ScheduleStep(spec.ForkExtendSeconds, () =>
        {
            FinishFork();
            PrepareCargoFault(command);
            if (FindCargoProblem(command) is { } alarmCode)
            {
                RetractFork(alarmCode);
                return;
            }

            ScheduleStep(spec.ForkTransferSeconds, () =>
            {
                TransferCargo(command);
                RetractFork(alarmCode: null);
            });
        });
    }

    private void RetractFork(string? alarmCode)
    {
        MoveFork(0, spec.ForkRetractSeconds);
        ScheduleStep(spec.ForkRetractSeconds, () =>
        {
            FinishFork();
            if (alarmCode is null)
            {
                Complete();
                return;
            }

            // 화물을 싣지 못했으면 할 일이 없는 상태다. 내리지 못했으면 다른 셀로 이어서 운반하도록 상태를 유지한다.
            if (_cargo is null || _command!.TaskNo is null)
            {
                ChangeState(CraneState.Idle);
            }

            Finish(CraneEventType.FaultOccurred, alarmCode);
        });
    }

    /// <summary>주입된 이상에 맞춰 실물을 장부와 어긋나게 만든다. 이상은 평소와 같은 검사로 드러난다.</summary>
    private void PrepareCargoFault(CraneCommand command)
    {
        var address = GetAddress(command);
        switch (_nextFault)
        {
            case CraneAlarmCodes.DoubleStorage when command.Type == CraneCommandType.Unload && !IsStation(command):
                if (warehouse.GetCell(address) is null)
                {
                    warehouse.PutCell(address, new Cargo($"UNKNOWN-{Location.FormatCode(craneNo, command.Side, command.Bay, command.Level, 1)}", 1));
                }

                break;
            case CraneAlarmCodes.EmptyRetrieval when command.Type == CraneCommandType.Load && !IsStation(command):
                if (warehouse.GetCell(address) is not null)
                {
                    warehouse.TakeCell(address);
                }

                break;
            case CraneAlarmCodes.Overweight when command.Type == CraneCommandType.Load && IsStation(command):
                warehouse.ReweighInbound(craneNo, spec.MaxLoadKg + 1);
                break;
            default:
                return;
        }

        _nextFault = null;
    }

    private string? FindCargoProblem(CraneCommand command)
    {
        if (command.Type == CraneCommandType.Unload)
        {
            return !IsStation(command) && warehouse.GetCell(GetAddress(command)) is not null ? CraneAlarmCodes.DoubleStorage : null;
        }

        var cargo = IsStation(command) ? warehouse.GetInbound(craneNo).FirstOrDefault() : warehouse.GetCell(GetAddress(command));
        if (cargo is null)
        {
            return CraneAlarmCodes.EmptyRetrieval;
        }

        return cargo.WeightKg > spec.MaxLoadKg ? CraneAlarmCodes.Overweight : null;
    }

    private void TransferCargo(CraneCommand command)
    {
        if (command.Type == CraneCommandType.Load)
        {
            _cargo = IsStation(command) ? warehouse.TakeInbound(craneNo) : warehouse.TakeCell(GetAddress(command));
            return;
        }

        if (!IsStation(command))
        {
            warehouse.PutCell(GetAddress(command), _cargo!);
        }
        else if (!warehouse.TryPutOutbound(craneNo, _cargo!))
        {
            throw new InvalidOperationException($"{craneNo}동 출고대 버퍼가 가득 차 화물을 내릴 수 없습니다.");
        }

        _cargo = null;
    }

    private CellAddress GetAddress(CraneCommand command) => new(craneNo, command.Side, command.Bay, command.Level);

    private void Complete()
    {
        if (_command!.TaskNo is null || _command.Type == CraneCommandType.Unload || _command.Type == CraneCommandType.Home)
        {
            ChangeState(CraneState.Idle);
        }

        Finish(CraneEventType.CommandCompleted, alarmCode: null);
    }

    private void Finish(CraneEventType type, string? alarmCode)
    {
        var commandId = _command!.CommandId;
        _command = null;
        _lastResult = new CraneCommandResult(commandId, alarmCode);
        Raise(type, commandId, alarmCode);
    }

    private void HaltWhereItIs()
    {
        _pendingStep?.Dispose();
        _pendingStep = null;
        _stepVersion++;
        _isRecovering = false;

        var now = clock.UtcNow;
        if (_travel is { } travel)
        {
            _travelDistance += travel.Horizontal.DistanceAt(travel.GetElapsedSeconds(now));
            _position = GetPosition(travel, now);
            _travel = null;
        }

        _forkExtension = GetForkExtension(now);
        _fork = null;
    }

    private void MoveFork(double targetExtension, double seconds) =>
        _fork = new ForkMotion(clock.UtcNow, _forkExtension, targetExtension, seconds);

    private void FinishFork()
    {
        _forkExtension = _fork!.To;
        _fork = null;
    }

    private void ScheduleStep(double seconds, Action step)
    {
        var version = ++_stepVersion;
        _pendingStep = clock.Schedule(clock.UtcNow.AddSeconds(seconds), () =>
        {
            Apply(() =>
            {
                // 시계가 이 단계를 꺼낸 직후 비상정지가 먼저 처리됐으면 실행하지 않는다.
                if (version == _stepVersion)
                {
                    step();
                }
            });
            return Task.CompletedTask;
        });
    }

    private void ChangeState(CraneState next)
    {
        if (_state == next)
        {
            return;
        }

        _state = Crane.AllowedTransitions.Move($"크레인 {craneNo}호기", _state, next);
        Raise(CraneEventType.StateChanged, _command?.CommandId);
    }

    private void Raise(CraneEventType type, Guid? commandId = null, string? alarmCode = null) =>
        _raised.Add(new CraneEvent(type, commandId, alarmCode, CreateStatus()));

    /// <summary>잠금 안에서 상태를 바꾸고, 이벤트는 잠금을 푼 뒤 알려 받는 쪽이 바로 다음 명령을 보낼 수 있게 한다.</summary>
    private void Apply(Action change)
    {
        CraneEvent[] events;
        lock (_lock)
        {
            change();
            events = _lastReported is null ? [.. _raised] : [];
            _raised.Clear();
        }

        foreach (var craneEvent in events)
        {
            EventRaised?.Invoke(this, craneEvent);
        }
    }

    private CraneStatus CreateStatus()
    {
        var now = clock.UtcNow;
        var elapsed = _travel?.GetElapsedSeconds(now) ?? 0;
        return new CraneStatus
        {
            CraneNo = craneNo,
            Mode = _mode,
            State = _state,
            Position = _travel is null ? _position : GetPosition(_travel, now),
            Target = _travel?.To,
            TravelSpeed = _travel?.Horizontal.SpeedAt(elapsed) ?? 0,
            LiftSpeed = _travel?.Vertical.SpeedAt(elapsed) ?? 0,
            ForkExtension = GetForkExtension(now),
            ForkSide = _forkSide,
            LoadedLpn = _cargo?.Lpn,
            CurrentCommand = _command,
            LastResult = _lastResult,
            TravelDistanceMeters = _travelDistance + (_travel?.Horizontal.DistanceAt(elapsed) ?? 0),
            ReportedAtUtc = now,
        };
    }

    private double GetForkExtension(DateTime now)
    {
        if (_fork is not { } fork)
        {
            return _forkExtension;
        }

        var progress = Math.Clamp((now - fork.StartedAt).TotalSeconds / fork.Seconds, 0, 1);
        return fork.From + ((fork.To - fork.From) * progress);
    }

    private CranePosition GetPosition(TravelMotion travel, DateTime now)
    {
        var elapsed = travel.GetElapsedSeconds(now);
        var bays = travel.Horizontal.DistanceAt(elapsed) / layout.BayPitchMeters;
        var levels = travel.Vertical.DistanceAt(elapsed) / layout.LevelPitchMeters;
        return new CranePosition(
            travel.From.Bay + (Math.Sign(travel.To.Bay - travel.From.Bay) * bays),
            travel.From.Level + (Math.Sign(travel.To.Level - travel.From.Level) * levels));
    }

    private sealed record TravelMotion(
        DateTime StartedAt, CranePosition From, CranePosition To, AxisMotion Horizontal, AxisMotion Vertical)
    {
        public double GetElapsedSeconds(DateTime now) => (now - StartedAt).TotalSeconds;
    }

    private sealed record ForkMotion(DateTime StartedAt, double From, double To, double Seconds);
}
