using AsrsDemo.Domain.Alarms;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Items;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Tests;

/// <summary>모든 (상태, 동작) 조합을 실행해 허용된 전이만 성공하는지 확인한다.</summary>
public class StateTransitionTests
{
    private static readonly DateTime Now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void WorkTask_allows_only_defined_transitions()
    {
        Dictionary<string, Action<WorkTask>> actions = new()
        {
            ["Send"] = t => t.MarkSent(),
            ["Enqueue"] = t => t.Enqueue(),
            ["Start"] = t => t.Start(Now),
            ["Complete"] = t => t.Complete(Now),
            ["Fail"] = t => t.Fail(),
            ["Cancel"] = t => t.Cancel(),
        };
        Dictionary<WorkTaskStatus, (string[] Path, string[] Allowed)> expected = new()
        {
            [WorkTaskStatus.Created] = ([], ["Send", "Cancel"]),
            [WorkTaskStatus.Sent] = (["Send"], ["Enqueue", "Fail", "Cancel"]),
            [WorkTaskStatus.Queued] = (["Send", "Enqueue"], ["Start", "Fail", "Cancel"]),
            [WorkTaskStatus.Executing] = (["Send", "Enqueue", "Start"], ["Complete", "Fail"]),
            [WorkTaskStatus.Error] = (["Send", "Enqueue", "Start", "Fail"], ["Start", "Enqueue", "Complete", "Cancel"]),
            [WorkTaskStatus.Completed] = (["Send", "Enqueue", "Start", "Complete"], []),
            [WorkTaskStatus.Cancelled] = (["Cancel"], []),
        };

        VerifyAll(CreateTask, t => t.Status, actions, expected);
    }

    [Fact]
    public void Location_allows_only_defined_transitions()
    {
        Dictionary<string, Action<Location>> actions = new()
        {
            ["ReserveIn"] = l => l.ReserveInbound(),
            ["CompleteIn"] = l => l.CompleteInbound(),
            ["CancelIn"] = l => l.CancelInbound(),
            ["ReserveOut"] = l => l.ReserveOutbound(),
            ["CompleteOut"] = l => l.CompleteOutbound(),
            ["CancelOut"] = l => l.CancelOutbound(),
        };
        Dictionary<LocationStatus, (string[] Path, string[] Allowed)> expected = new()
        {
            [LocationStatus.Empty] = ([], ["ReserveIn"]),
            [LocationStatus.InReserved] = (["ReserveIn"], ["CompleteIn", "CancelIn"]),
            [LocationStatus.Occupied] = (["ReserveIn", "CompleteIn"], ["ReserveOut"]),
            [LocationStatus.OutReserved] = (["ReserveIn", "CompleteIn", "ReserveOut"], ["CompleteOut", "CancelOut"]),
        };

        VerifyAll(CreateLocation, l => l.Status, actions, expected);
    }

    [Fact]
    public void Pallet_allows_only_defined_transitions()
    {
        Dictionary<string, Action<Pallet>> actions = new()
        {
            ["Arrive"] = p => p.ArriveAtInboundStation(),
            ["OntoCrane"] = p => p.MoveOntoCrane(),
            ["Store"] = p => p.StoreInRack("01-L-01-01-1", Now),
            ["ToOutbound"] = p => p.ArriveAtOutboundStation(),
            ["Ship"] = p => p.Ship(),
            ["Return"] = p => p.Return(),
        };
        Dictionary<PalletPositionType, (string[] Path, string[] Allowed)> expected = new()
        {
            [PalletPositionType.Expected] = ([], ["Arrive", "Return"]),
            [PalletPositionType.InboundStation] = (["Arrive"], ["OntoCrane", "Return"]),
            [PalletPositionType.Crane] = (["Arrive", "OntoCrane"], ["Store", "ToOutbound", "Return"]),
            [PalletPositionType.Rack] = (["Arrive", "OntoCrane", "Store"], ["OntoCrane"]),
            [PalletPositionType.OutboundStation] = (["Arrive", "OntoCrane", "ToOutbound"], ["Ship"]),
            [PalletPositionType.Shipped] = (["Arrive", "OntoCrane", "ToOutbound", "Ship"], []),
            [PalletPositionType.Returned] = (["Return"], []),
        };

        VerifyAll(CreatePallet, p => p.PositionType, actions, expected);
    }

    [Fact]
    public void Alarm_allows_only_defined_transitions()
    {
        Dictionary<string, Action<Alarm>> actions = new()
        {
            ["Ack"] = a => a.Acknowledge(Now),
            ["Clear"] = a =>
            {
                a.RecordAction("리셋");
                a.Clear(Now);
            },
        };
        Dictionary<AlarmStatus, (string[] Path, string[] Allowed)> expected = new()
        {
            [AlarmStatus.Raised] = ([], ["Ack"]),
            [AlarmStatus.Acknowledged] = (["Ack"], ["Clear"]),
            [AlarmStatus.Cleared] = (["Ack", "Clear"], []),
        };

        VerifyAll(() => new Alarm("E101", 1, null, AlarmSeverity.Error, Now), a => a.Status, actions, expected);
    }

    [Fact]
    public void Crane_allows_only_defined_transitions()
    {
        var actions = Enum.GetValues<CraneState>()
            .ToDictionary(s => s.ToString(), s => (Action<Crane>)(c => c.ChangeState(s, new CranePosition(1, 1))));
        string[] stops = ["Fault", "EStop"];
        Dictionary<CraneState, (string[] Path, string[] Allowed)> expected = new()
        {
            [CraneState.Idle] = ([], ["MovingToSource", "MovingToDest", "Loading", "Unloading", .. stops]),
            [CraneState.MovingToSource] = (["MovingToSource"], ["Loading", "Idle", .. stops]),
            [CraneState.Loading] = (["MovingToSource", "Loading"], ["MovingToDest", "Idle", .. stops]),
            [CraneState.MovingToDest] = (["MovingToDest"], ["Unloading", "Idle", .. stops]),
            [CraneState.Unloading] = (["MovingToDest", "Unloading"], ["Idle", "MovingToDest", .. stops]),
            [CraneState.Fault] = (["Fault"], ["Idle", "EStop"]),
            [CraneState.EStop] = (["EStop"], ["Idle"]),
        };

        VerifyAll(() => new Crane(1), c => c.State, actions, expected);
    }

    [Fact]
    public void Blocked_location_cannot_be_reserved_until_unblocked()
    {
        var location = CreateLocation();
        location.Block("점검");
        Assert.Throws<InvalidOperationException>(location.ReserveInbound);

        location.Unblock();
        location.ReserveInbound();

        Assert.Equal(LocationStatus.InReserved, location.Status);
    }

    [Fact]
    public void Relocated_pallet_keeps_its_first_inbound_time()
    {
        var pallet = CreatePallet();
        pallet.ArriveAtInboundStation();
        pallet.MoveOntoCrane();
        pallet.StoreInRack("01-L-01-01-1", Now);

        pallet.MoveOntoCrane();
        Assert.Null(pallet.LocationCode);
        pallet.StoreInRack("01-L-02-01-1", Now.AddDays(1));

        Assert.Equal(Now, pallet.InboundAt);
        Assert.Equal("01-L-02-01-1", pallet.LocationCode);
    }

    [Theory]
    [InlineData(HeightClass.Low, HeightClass.Low, 1000, true)]
    [InlineData(HeightClass.Low, HeightClass.High, 500, false)]
    [InlineData(HeightClass.High, HeightClass.Low, 500, true)]
    [InlineData(HeightClass.High, HeightClass.High, 1000.1, false)]
    public void Location_checks_weight_and_height(HeightClass cell, HeightClass load, double weight, bool fits) =>
        Assert.Equal(fits, new Location(1, RackSide.Left, 1, 1, 1, 1000, cell, AbcClass.A).Fits(weight, load));

    [Fact]
    public void Location_code_uses_the_documented_format() =>
        Assert.Equal("01-L-05-03-1", Location.FormatCode(1, RackSide.Left, 5, 3, 1));

    private static WorkTask CreateTask() =>
        new("T1", WorkTaskType.Inbound, "O1", 1, "P1", "IN", "01-L-01-01-1", 1, 5, Now);

    private static Location CreateLocation() => new(1, RackSide.Left, 1, 1, 1, 1000, HeightClass.Low, AbcClass.A);

    private static Pallet CreatePallet() => new("P1", "ITEM", "LOT", 10, 100, null);

    private static void VerifyAll<TEntity, TState>(
        Func<TEntity> create,
        Func<TEntity, TState> getState,
        Dictionary<string, Action<TEntity>> actions,
        Dictionary<TState, (string[] Path, string[] Allowed)> expected)
        where TState : struct, Enum
    {
        Assert.Equal(Enum.GetValues<TState>().Order(), expected.Keys.Order());

        foreach (var (state, (path, allowed)) in expected)
        {
            foreach (var (name, action) in actions)
            {
                var entity = create();
                Array.ForEach(path, step => actions[step](entity));
                Assert.Equal(state, getState(entity));

                var error = Record.Exception(() => action(entity));

                if (allowed.Contains(name))
                {
                    Assert.True(error is null, $"{state} → {name}: 허용되어야 하지만 실패함: {error?.Message}");
                }
                else
                {
                    Assert.True(error is InvalidStateTransitionException, $"{state} → {name}: 거부되어야 함");
                    Assert.Equal(state, getState(entity));
                }
            }
        }
    }
}
