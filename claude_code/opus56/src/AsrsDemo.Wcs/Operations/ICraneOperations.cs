using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Wcs.Operations;

/// <summary>크레인이 지금 하는 일. 어느 스레드에서든 읽을 수 있다.</summary>
/// <param name="TaskNo">실행 중인 자동 작업. 없으면 null.</param>
/// <param name="Utilization">가동률(0~1). 프로그램을 시작한 뒤의 (이동 + 포크 동작 시간) ÷ (전체 시간 − Offline 시간).</param>
/// <param name="IsManualPending">작업을 마치는 대로 수동 모드로 바꾸도록 요청된 상태.</param>
/// <param name="LastManualResult">마지막 수동 조작의 결과. 없으면 null.</param>
/// <param name="IsOffline">통신이 끊겨 크레인의 현재 상태를 알 수 없으면 true.</param>
public sealed record CraneActivity(
    string? TaskNo, string? FromPos, string? ToPos, double Utilization, bool IsManualPending, string? LastManualResult, bool IsOffline)
{
    /// <summary>복합 동작으로 묶여 지금 작업에 이어서 할 출고 작업. 없으면 null.</summary>
    public string? NextTaskNo { get; init; }
}

/// <summary>이상이나 프로그램 종료로 멈춘 작업을 작업자가 어떻게 할지.</summary>
public enum TaskRecovery
{
    /// <summary>화물을 실었으면 목적지로 이어서 옮기고, 싣기 전이면 처음부터 다시 한다.</summary>
    Resume,

    /// <summary>작업자가 화물을 목적지에 직접 옮겨 놓았다.</summary>
    Complete,

    /// <summary>작업을 그만둔다. 실은 입고 화물은 반려하고, 실은 출고 화물은 꺼낸 셀에 되돌려 놓는다.</summary>
    Cancel,
}

/// <summary>작업자의 크레인 조작. 받아들일 수 없으면 사유를 담은 <see cref="BusinessRuleException"/>을 던진다.</summary>
public interface ICraneOperations
{
    CraneActivity GetActivity(int craneNo);

    /// <summary>비상정지 버튼이 눌려 있으면 true.</summary>
    bool IsEmergencyStopped { get; }

    /// <summary>작업 중인 크레인은 그 작업을 마친 뒤 수동 모드로 바뀐다.</summary>
    /// <returns>바로 바뀌었으면 true, 작업을 마친 뒤 바뀔 예정이면 false.</returns>
    Task<bool> ChangeModeAsync(int craneNo, CraneMode mode);

    /// <summary>수동 이동·홈 복귀. 동작이 끝나기를 기다리지 않는다.</summary>
    Task MoveManuallyAsync(int craneNo, int bay, int level);

    /// <summary>현재 위치의 셀에서 수동으로 싣거나 내린다. 동작이 끝나기를 기다리지 않는다.</summary>
    /// <param name="type"><see cref="CraneCommandType.Load"/> 또는 <see cref="CraneCommandType.Unload"/>.</param>
    Task HandleCargoManuallyAsync(int craneNo, CraneCommandType type, RackSide side);

    /// <summary>모든 크레인을 즉시 멈춘다. 일시정지나 통신 끊김 중에도 동작한다.</summary>
    Task EmergencyStopAsync();

    /// <summary>비상정지를 푼다. 크레인은 하나씩 <see cref="ResetAsync"/>해야 다시 움직인다.</summary>
    Task ReleaseEmergencyStopAsync();

    /// <summary>이상이나 비상정지로 멈춘 크레인을 다시 움직일 수 있게 한다. 관련 알람을 먼저 확인해야 한다.</summary>
    Task ResetAsync(int craneNo);

    Task RecoverTaskAsync(int craneNo, string taskNo, TaskRecovery recovery);
}
