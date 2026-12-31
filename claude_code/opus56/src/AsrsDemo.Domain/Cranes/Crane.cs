using AsrsDemo.Domain.Common;

namespace AsrsDemo.Domain.Cranes;

/// <summary>크레인의 저장 상태. 실시간 좌표는 메모리에 두고 상태가 바뀔 때만 이 값을 갱신한다.</summary>
public sealed class Crane
{
    /// <summary>크레인 상태 전이표. 저장 상태와 크레인 드라이버가 함께 사용한다.</summary>
    public static StateTransitions<CraneState> AllowedTransitions { get; } = new(new Dictionary<CraneState, CraneState[]>
    {
        // 자동 작업은 항상 이동부터 시작한다. 나머지는 수동 조작이거나, 이상 복구 후 화물을 실은 채 또는 제자리에서 이어 하는 경우다.
        [CraneState.Idle] =
        [
            CraneState.MovingToSource, CraneState.MovingToDest, CraneState.Loading, CraneState.Unloading,
            CraneState.Fault, CraneState.EStop,
        ],
        // 이동 → Idle: 수동 이동이나 대기 위치 이동을 마친 경우
        [CraneState.MovingToSource] = [CraneState.Loading, CraneState.Idle, CraneState.Fault, CraneState.EStop],
        // Loading → Idle: 공출고(E102)나 과중량(E202)으로 화물을 싣지 못한 경우, 또는 수동 적재를 마친 경우
        [CraneState.Loading] = [CraneState.MovingToDest, CraneState.Idle, CraneState.Fault, CraneState.EStop],
        [CraneState.MovingToDest] = [CraneState.Unloading, CraneState.Idle, CraneState.Fault, CraneState.EStop],
        // Unloading → MovingToDest: 이중입고(E101)로 다른 셀을 다시 배정받은 경우
        [CraneState.Unloading] = [CraneState.Idle, CraneState.MovingToDest, CraneState.Fault, CraneState.EStop],
        [CraneState.Fault] = [CraneState.Idle, CraneState.EStop],
        [CraneState.EStop] = [CraneState.Idle],
    });

    public Crane(int craneNo)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(craneNo);
        CraneNo = craneNo;
    }

    /// <summary>담당 동 번호와 같다.</summary>
    public int CraneNo { get; private set; }

    public CraneMode Mode { get; private set; } = CraneMode.Auto;
    public CraneState State { get; private set; } = CraneState.Idle;
    public double CurrentBay { get; private set; } = CranePosition.Station.Bay;
    public double CurrentLevel { get; private set; } = CranePosition.Station.Level;
    public string? LoadedLpn { get; private set; }
    public string? CurrentTaskNo { get; private set; }

    /// <summary>누적 주행거리(m).</summary>
    public double TotalDistance { get; private set; }

    public int TotalCycles { get; private set; }

    public void ChangeMode(CraneMode mode) => Mode = mode;

    public void ChangeState(CraneState next, CranePosition position)
    {
        State = AllowedTransitions.Move($"크레인 {CraneNo}호기", State, next);
        CurrentBay = position.Bay;
        CurrentLevel = position.Level;
    }

    /// <summary>
    /// 크레인이 보고한 상태를 그대로 받아들인다. 전이 규칙은 크레인이 지키며, 통신이 끊긴 사이의 중간 상태는 알 수 없다.
    /// </summary>
    public void Synchronize(CraneState reported, CranePosition position)
    {
        State = reported;
        CurrentBay = position.Bay;
        CurrentLevel = position.Level;
    }

    public void AssignTask(string taskNo)
    {
        if (CurrentTaskNo is not null)
        {
            throw new InvalidOperationException($"크레인 {CraneNo}호기는 이미 작업 {CurrentTaskNo}을(를) 수행 중입니다.");
        }

        CurrentTaskNo = taskNo;
    }

    public void ReleaseTask() => CurrentTaskNo = null;

    public void Load(string lpn)
    {
        if (LoadedLpn is not null)
        {
            throw new InvalidOperationException($"크레인 {CraneNo}호기에 이미 화물 {LoadedLpn}이(가) 있습니다.");
        }

        LoadedLpn = lpn;
    }

    public void Unload()
    {
        if (LoadedLpn is null)
        {
            throw new InvalidOperationException($"크레인 {CraneNo}호기에 내릴 화물이 없습니다.");
        }

        LoadedLpn = null;
    }

    public void RecordCycle(double distanceMeters)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(distanceMeters);
        TotalDistance += distanceMeters;
        TotalCycles++;
    }
}
