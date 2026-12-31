using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Contracts.Cranes;

public enum CraneCommandType
{
    /// <summary>지정한 칸·층으로 이동. 0칸 1층은 입출고대 앞이다.</summary>
    Move,

    /// <summary>현재 위치에서 화물을 싣는다. 입출고대 앞이면 입고대에서 싣는다.</summary>
    Load,

    /// <summary>현재 위치에 화물을 내린다. 입출고대 앞이면 출고대에 내린다.</summary>
    Unload,

    /// <summary>입출고대 앞으로 복귀. 칸·층 값은 무시한다.</summary>
    Home,
}

/// <param name="Side">포크 방향. 적재·하역에만 쓴다.</param>
/// <param name="Bay">이동 목적지. 적재·하역이면 작업할 위치이며 크레인의 현재 위치와 같아야 한다.</param>
/// <param name="TaskNo">작업 번호. 대기 위치 이동이나 수동 조작처럼 작업과 무관하면 null.</param>
/// <param name="IsManual">작업자의 수동 조작이면 true. Manual 모드에서만 실행된다.</param>
public sealed record CraneCommand(
    Guid CommandId,
    CraneCommandType Type,
    RackSide Side,
    int Bay,
    int Level,
    string? TaskNo,
    bool IsManual = false);

/// <param name="RejectReason">거부된 경우의 사유. 수락이면 null.</param>
public sealed record CommandAck(Guid CommandId, bool Accepted, string? RejectReason);
