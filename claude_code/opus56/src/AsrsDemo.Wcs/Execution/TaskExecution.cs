using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Wcs.Execution;

/// <summary>크레인이 화물을 싣거나 내리는 위치.</summary>
internal readonly record struct CraneStop(RackSide Side, int Bay, int Level)
{
    // 입출고대에서는 포크 방향을 구분하지 않으므로 항상 있는 왼쪽 면을 쓴다.
    public static CraneStop Station { get; } =
        new(RackSide.Left, (int)CranePosition.Station.Bay, (int)CranePosition.Station.Level);

    public static CraneStop At(Location cell) => new(cell.Side, cell.Bay, cell.Level);
}

/// <summary>실행 중인 작업 하나의 진행 상황: 이동 → 적재 → 이동 → 하역.</summary>
internal sealed class TaskExecution(string taskNo, string lpn, string fromPos, string toPos, CraneStop from, CraneStop to, bool isLoaded)
{
    private readonly (CraneCommandType Type, CraneStop Stop)[] _steps =
    [
        (CraneCommandType.Move, from),
        (CraneCommandType.Load, from),
        (CraneCommandType.Move, to),
        (CraneCommandType.Unload, to),
    ];

    // 화물을 이미 싣고 있으면 목적지로 이동하는 단계부터 한다.
    private int _index = isLoaded ? 2 : 0;

    public string TaskNo => taskNo;

    public string Lpn => lpn;

    public string FromPos => fromPos;

    public string ToPos => toPos;

    public CraneCommandType CurrentStep => _steps[_index].Type;

    /// <summary>크레인에 보낸 명령. 아직 보내지 않았으면 null.</summary>
    public Guid? CommandId { get; private set; }

    public CraneCommand CreateCommand()
    {
        var (type, stop) = _steps[_index];
        var command = new CraneCommand(Guid.NewGuid(), type, stop.Side, stop.Bay, stop.Level, taskNo);
        CommandId = command.CommandId;
        return command;
    }

    public void MoveToNextStep()
    {
        _index++;
        CommandId = null;
    }

    /// <summary>크레인에 전달되지 않은 명령을 다음에 다시 만들어 보내게 한다.</summary>
    public void ForgetCommand() => CommandId = null;
}
