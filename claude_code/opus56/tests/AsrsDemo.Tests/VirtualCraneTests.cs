using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Simulator;
using Microsoft.Extensions.Logging.Abstractions;

namespace AsrsDemo.Tests;

public class VirtualCraneTests
{
    private const double ForkCycleSeconds = 7.5;
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Cargo Pallet = new("P1", 500);

    private readonly ManualTimeProvider _real = new();
    private readonly WarehouseLayout _layout = new();
    private readonly CraneSpec _spec = new();
    private readonly SimulationClock _clock;
    private readonly VirtualWarehouse _warehouse;
    private readonly VirtualCrane _crane;
    private readonly List<CraneEvent> _events = [];

    public VirtualCraneTests()
    {
        _clock = new SimulationClock(_real, NullLogger<SimulationClock>.Instance);
        _clock.Reset(Start);
        _warehouse = new VirtualWarehouse(_layout);
        _crane = new VirtualCrane(1, _spec, _layout, _warehouse, _clock);
        _crane.EventRaised += (_, e) => _events.Add(e);
    }

    [Fact]
    public async Task Inbound_task_moves_cargo_from_station_to_cell()
    {
        _warehouse.TryPutInbound(1, Pallet);

        await RunAsync(Task(CraneCommandType.Load, 0, 1));
        await RunAsync(Task(CraneCommandType.Move, 20, 10));
        Assert.Equal("P1", _crane.GetStatus().LoadedLpn);
        await RunAsync(Task(CraneCommandType.Unload, 20, 10));

        Assert.Equal(Pallet, _warehouse.GetCell(new(1, RackSide.Left, 20, 10)));
        Assert.Empty(_warehouse.GetInbound(1));
        Assert.Null(_crane.GetStatus().LoadedLpn);
        Assert.Equal(
            [CraneState.Loading, CraneState.MovingToDest, CraneState.Unloading, CraneState.Idle],
            _events.Where(e => e.Type == CraneEventType.StateChanged).Select(e => e.Status.State));
        // 0칸 → 20칸은 28 m
        Assert.Equal(28, _crane.GetStatus().TravelDistanceMeters, 6);
    }

    [Fact]
    public async Task Outbound_task_moves_cargo_from_cell_to_station()
    {
        _warehouse.PutCell(new(1, RackSide.Left, 5, 3), Pallet);

        await RunAsync(Task(CraneCommandType.Move, 5, 3));
        await RunAsync(Task(CraneCommandType.Load, 5, 3));
        await RunAsync(Task(CraneCommandType.Move, 0, 1));
        await RunAsync(Task(CraneCommandType.Unload, 0, 1));

        Assert.Equal([Pallet], _warehouse.GetOutbound(1));
        Assert.Null(_warehouse.GetCell(new(1, RackSide.Left, 5, 3)));
        Assert.Equal(CraneState.Idle, _crane.GetStatus().State);
    }

    [Fact]
    public async Task Move_and_fork_take_exactly_the_calculated_time()
    {
        var calculator = new TravelTimeCalculator(_spec, _layout);
        _warehouse.PutCell(new(1, RackSide.Left, 20, 10), Pallet);

        var travel = await RunAsync(Task(CraneCommandType.Move, 20, 10));
        var fork = await RunAsync(Task(CraneCommandType.Load, 20, 10));

        Assert.Equal(calculator.GetTravelSeconds(CranePosition.Station, new(20, 10)), travel, 5);
        Assert.Equal(ForkCycleSeconds, fork, 5);
    }

    [Fact]
    public async Task Position_and_speed_follow_the_velocity_profile()
    {
        await SendAcceptedAsync(Task(CraneCommandType.Move, 20, 1));
        var total = new AxisMotion(28, _spec.TravelSpeedMetersPerMinute / 60, _spec.TravelAcceleration).DurationSeconds;

        await AdvanceAsync(2);
        Assert.Equal(1.0, _crane.GetStatus().TravelSpeed, 5);
        Assert.Equal(1.0 / _layout.BayPitchMeters, _crane.GetStatus().Position.Bay, 5);

        await AdvanceAsync((total / 2) - 2);
        Assert.Equal(160.0 / 60, _crane.GetStatus().TravelSpeed, 5);
        Assert.Equal(10, _crane.GetStatus().Position.Bay, 4);

        await AdvanceAsync(total);
        Assert.Equal((0.0, new CranePosition(20, 1)), (_crane.GetStatus().TravelSpeed, _crane.GetStatus().Position));
    }

    [Fact]
    public async Task Move_is_rejected_while_the_fork_is_out()
    {
        _warehouse.TryPutInbound(1, Pallet);
        await SendAcceptedAsync(Task(CraneCommandType.Load, 0, 1));
        await AdvanceAsync(1);
        Assert.False(_crane.GetStatus().IsForkCentered);

        await AssertRejectedAsync(Task(CraneCommandType.Move, 3, 3), "포크가 중앙에 있지 않아");
    }

    [Fact]
    public async Task Fork_is_rejected_while_moving()
    {
        await SendAcceptedAsync(Task(CraneCommandType.Move, 5, 5));
        await AdvanceAsync(1);

        await AssertRejectedAsync(Task(CraneCommandType.Load, 5, 5), "이동 중에는 포크를");
        await AssertRejectedAsync(Task(CraneCommandType.Move, 6, 6), "이미 다른 명령을");
    }

    [Fact]
    public async Task Load_needs_an_empty_carriage_and_unload_needs_cargo()
    {
        await AssertRejectedAsync(Task(CraneCommandType.Unload, 0, 1), "내릴 화물이 없습니다");
        await AssertRejectedAsync(Task(CraneCommandType.Load, 0, 1), "입고대에 화물이 없습니다");
        _warehouse.TryPutInbound(1, Pallet);
        _warehouse.TryPutInbound(1, new Cargo("P2", 500));

        await RunAsync(Task(CraneCommandType.Load, 0, 1));

        await AssertRejectedAsync(Task(CraneCommandType.Load, 0, 1), "이미 화물 P1");
    }

    [Fact]
    public async Task Unload_is_rejected_when_the_outbound_buffer_is_full()
    {
        for (var i = 0; i < _layout.StationBufferCapacity; i++)
        {
            Assert.True(_warehouse.TryPutOutbound(1, new Cargo($"X{i}", 1)));
        }

        Assert.False(_warehouse.TryPutOutbound(1, new Cargo("X9", 1)));
        _warehouse.TryPutInbound(1, Pallet);
        await RunAsync(Task(CraneCommandType.Load, 0, 1));

        await AssertRejectedAsync(Task(CraneCommandType.Unload, 0, 1), "출고대 버퍼가 가득");
    }

    [Theory]
    [InlineData(CraneCommandType.Move, 21, 1, RackSide.Left, "없는 위치")]
    [InlineData(CraneCommandType.Move, 0, 2, RackSide.Left, "없는 위치")]
    [InlineData(CraneCommandType.Load, 3, 3, RackSide.Left, "있지 않습니다")]
    [InlineData(CraneCommandType.Load, 0, 1, RackSide.Right, "설치되지 않은")]
    public async Task Impossible_targets_are_rejected(CraneCommandType type, int bay, int level, RackSide side, string reason) =>
        await AssertRejectedAsync(Task(type, bay, level) with { Side = side }, reason);

    [Fact]
    public async Task Mode_decides_which_commands_are_accepted()
    {
        var ct = TestContext.Current.CancellationToken;
        await AssertRejectedAsync(Manual(CraneCommandType.Home), "Manual 모드에서만");

        Assert.True((await _crane.ChangeModeAsync(CraneMode.Manual, ct)).Accepted);
        await AssertRejectedAsync(Task(CraneCommandType.Move, 1, 1), "Auto 모드가 아니어서");
        await SendAcceptedAsync(Manual(CraneCommandType.Move) with { Bay = 2, Level = 2 });
        Assert.False((await _crane.ChangeModeAsync(CraneMode.Auto, ct)).Accepted);
        await AdvanceAsync(60);
        Assert.Equal((CraneState.Idle, new CranePosition(2, 2)), (_crane.GetStatus().State, _crane.GetStatus().Position));

        Assert.True((await _crane.ChangeModeAsync(CraneMode.Offline, ct)).Accepted);
        await AssertRejectedAsync(Task(CraneCommandType.Move, 1, 1), "Offline");
        await AssertRejectedAsync(Manual(CraneCommandType.Home), "Offline");
    }

    [Fact]
    public async Task Double_storage_keeps_the_cargo_and_allows_another_cell()
    {
        _warehouse.PutCell(new(1, RackSide.Left, 1, 1), new Cargo("OLD", 100));
        _warehouse.TryPutInbound(1, Pallet);
        await RunAsync(Task(CraneCommandType.Load, 0, 1));
        await RunAsync(Task(CraneCommandType.Move, 1, 1));

        await RunAsync(Task(CraneCommandType.Unload, 1, 1), CraneAlarmCodes.DoubleStorage);
        Assert.Equal(("P1", true), (_crane.GetStatus().LoadedLpn, _crane.GetStatus().IsForkCentered));

        await RunAsync(Task(CraneCommandType.Move, 2, 1));
        await RunAsync(Task(CraneCommandType.Unload, 2, 1));
        Assert.Equal(Pallet, _warehouse.GetCell(new(1, RackSide.Left, 2, 1)));
    }

    [Fact]
    public async Task Empty_retrieval_leaves_the_crane_ready()
    {
        await RunAsync(Task(CraneCommandType.Move, 4, 4));

        await RunAsync(Task(CraneCommandType.Load, 4, 4), CraneAlarmCodes.EmptyRetrieval);

        Assert.Equal((CraneState.Idle, null), (_crane.GetStatus().State, _crane.GetStatus().LoadedLpn));
    }

    [Fact]
    public async Task Overweight_cargo_stays_at_the_station()
    {
        _warehouse.TryPutInbound(1, new Cargo("HEAVY", _spec.MaxLoadKg + 1));

        await RunAsync(Task(CraneCommandType.Load, 0, 1), CraneAlarmCodes.Overweight);

        Assert.Equal("HEAVY", Assert.Single(_warehouse.GetInbound(1)).Lpn);
        Assert.Equal(CraneState.Idle, _crane.GetStatus().State);
    }

    [Fact]
    public async Task Fork_fault_stops_the_crane_until_reset()
    {
        _warehouse.TryPutInbound(1, Pallet);
        _crane.FailNextForkOperation();

        await RunAsync(Task(CraneCommandType.Load, 0, 1), CraneAlarmCodes.ForkTimeout);
        Assert.Equal((CraneState.Fault, false), (_crane.GetStatus().State, _crane.GetStatus().IsForkCentered));
        await AssertRejectedAsync(Task(CraneCommandType.Load, 0, 1), "Fault 상태");
        await AssertRejectedAsync(Task(CraneCommandType.Move, 1, 1), "포크가 중앙에 있지 않아");

        await _crane.ResetAsync(TestContext.Current.CancellationToken);
        Assert.Equal(CraneState.Fault, _crane.GetStatus().State);
        await AdvanceAsync(_spec.ForkRetractSeconds);
        Assert.Equal((CraneState.Idle, true), (_crane.GetStatus().State, _crane.GetStatus().IsForkCentered));

        await RunAsync(Task(CraneCommandType.Load, 0, 1));
        Assert.Equal("P1", _crane.GetStatus().LoadedLpn);
    }

    [Fact]
    public async Task Emergency_stop_freezes_the_crane_and_drops_the_command()
    {
        var ct = TestContext.Current.CancellationToken;
        await SendAcceptedAsync(Task(CraneCommandType.Move, 20, 10));
        await AdvanceAsync(5);
        var before = _crane.GetStatus();

        await _crane.StopAsync(ct);
        await AdvanceAsync(60);

        var stopped = _crane.GetStatus();
        Assert.Equal((CraneState.EStop, before.Position, 0.0), (stopped.State, stopped.Position, stopped.TravelSpeed));
        Assert.Equal(before.TravelDistanceMeters, stopped.TravelDistanceMeters, 6);
        Assert.Null(stopped.CurrentCommand);
        Assert.DoesNotContain(_events, e => e.Type == CraneEventType.CommandCompleted);
        await AssertRejectedAsync(Task(CraneCommandType.Move, 1, 1), "EStop 상태");

        await _crane.ResetAsync(ct);
        await RunAsync(Task(CraneCommandType.Move, 1, 1));
        Assert.Equal(new CranePosition(1, 1), _crane.GetStatus().Position);
    }

    [Fact]
    public async Task Emergency_stop_during_reset_requires_another_reset()
    {
        var ct = TestContext.Current.CancellationToken;
        _warehouse.TryPutInbound(1, Pallet);
        await SendAcceptedAsync(Task(CraneCommandType.Load, 0, 1));
        await AdvanceAsync(3);
        await _crane.StopAsync(ct);
        await _crane.ResetAsync(ct);
        await AdvanceAsync(1);

        await _crane.StopAsync(ct);
        await AdvanceAsync(10);
        Assert.Equal(CraneState.EStop, _crane.GetStatus().State);
        Assert.InRange(_crane.GetStatus().ForkExtension, 0.6, 0.7);

        await _crane.ResetAsync(ct);
        await AdvanceAsync(3);
        Assert.Equal((CraneState.Idle, true), (_crane.GetStatus().State, _crane.GetStatus().IsForkCentered));
        Assert.Single(_warehouse.GetInbound(1));
    }

    [Fact]
    public async Task Results_are_identical_at_every_speed()
    {
        var normal = await RunCyclesAsync(speed: 1, tickMilliseconds: 16);
        var irregular = await RunCyclesAsync(speed: 5, tickMilliseconds: 73);
        var fast = await RunCyclesAsync(speed: 20, tickMilliseconds: 31);

        // 크레인 3대 × 5회 × (이동·적재·이동·하역)
        Assert.Equal(3 * 5 * 4, normal.Count(line => line.Contains(nameof(CraneEventType.CommandCompleted))));
        Assert.Equal(normal, irregular);
        Assert.Equal(normal, fast);
    }

    /// <summary>크레인 3대가 완료 이벤트마다 다음 명령을 이어 보내는 작업을 실행하고 모든 이벤트를 기록한다.</summary>
    private async Task<List<string>> RunCyclesAsync(int speed, int tickMilliseconds)
    {
        var real = new ManualTimeProvider();
        var clock = new SimulationClock(real, NullLogger<SimulationClock>.Instance);
        clock.Reset(Start);
        clock.SetSpeed(speed);
        var warehouse = new VirtualWarehouse(_layout);
        var log = new List<string>();
        var remaining = _layout.Aisles;

        for (var no = 1; no <= _layout.Aisles; no++)
        {
            var commands = new Queue<CraneCommand>();
            for (var i = 1; i <= 5; i++)
            {
                var (from, to) = ((Bay: i, Level: i), (Bay: 20 - (i * no), Level: 10 - i));
                warehouse.PutCell(new(no, RackSide.Left, from.Bay, from.Level), new Cargo($"P{no}-{i}", 100));
                commands.Enqueue(Task(CraneCommandType.Move, from.Bay, from.Level));
                commands.Enqueue(Task(CraneCommandType.Load, from.Bay, from.Level));
                commands.Enqueue(Task(CraneCommandType.Move, to.Bay, to.Level));
                commands.Enqueue(Task(CraneCommandType.Unload, to.Bay, to.Level));
            }

            var crane = new VirtualCrane(no, _spec, _layout, warehouse, clock);
            crane.EventRaised += (_, e) =>
            {
                log.Add($"{e.Status.ReportedAtUtc:O} {e.Status.CraneNo} {e.Type} {e.Status.State} {e.Status.Position} {e.Status.LoadedLpn}");
                if (e.Type != CraneEventType.CommandCompleted)
                {
                    return;
                }

                if (commands.TryDequeue(out var next))
                {
                    clock.Schedule(clock.UtcNow, () => crane.SendAsync(next, default));
                }
                else
                {
                    remaining--;
                }
            };
            clock.Schedule(Start.AddSeconds(1), () => crane.SendAsync(commands.Dequeue(), default));
        }

        for (var i = 0; i < 100_000 && remaining > 0; i++)
        {
            real.Advance(TimeSpan.FromMilliseconds(tickMilliseconds));
            await clock.TickAsync();
        }

        Assert.Equal(0, remaining);
        return log;
    }

    private static CraneCommand Task(CraneCommandType type, int bay, int level) =>
        new(Guid.NewGuid(), type, RackSide.Left, bay, level, "T1");

    private static CraneCommand Manual(CraneCommandType type) =>
        new(Guid.NewGuid(), type, RackSide.Left, 0, 1, null, IsManual: true);

    private Task AdvanceAsync(double seconds) => _clock.AdvanceToAsync(_clock.UtcNow.AddSeconds(seconds));

    private async Task SendAcceptedAsync(CraneCommand command)
    {
        var ack = await _crane.SendAsync(command, TestContext.Current.CancellationToken);
        Assert.True(ack.Accepted, ack.RejectReason);
        Assert.Equal(command.CommandId, ack.CommandId);
    }

    private async Task AssertRejectedAsync(CraneCommand command, string reason)
    {
        var before = _crane.GetStatus();
        var ack = await _crane.SendAsync(command, TestContext.Current.CancellationToken);
        Assert.False(ack.Accepted);
        Assert.Contains(reason, ack.RejectReason);
        Assert.Equal(before, _crane.GetStatus());
    }

    /// <summary>명령을 끝까지 실행하고 걸린 시뮬레이션 시간(초)을 돌려준다.</summary>
    private async Task<double> RunAsync(CraneCommand command, string? expectedAlarm = null)
    {
        var startedAt = _clock.UtcNow;
        await SendAcceptedAsync(command);
        await AdvanceAsync(120);
        var result = Assert.Single(_events, e => e.CommandId == command.CommandId && e.Type != CraneEventType.StateChanged);
        Assert.Equal(expectedAlarm, result.AlarmCode);
        Assert.Equal(expectedAlarm is null ? CraneEventType.CommandCompleted : CraneEventType.FaultOccurred, result.Type);
        return (result.Status.ReportedAtUtc - startedAt).TotalSeconds;
    }
}
