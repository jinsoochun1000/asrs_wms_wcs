using AsrsDemo.Domain.Tasks;

namespace AsrsDemo.Contracts.Messages;

/// <summary>TaskCreate 본문.</summary>
public sealed record TaskCreatePayload(
    WorkTaskType TaskType, string Lpn, string FromPos, string ToPos, int CraneNo, int Priority);

/// <summary>TaskCancel 본문.</summary>
public sealed record TaskCancelPayload(string Reason);

/// <summary>TaskReassign 본문. 바뀐 뒤의 전체 경로를 담는다.</summary>
public sealed record TaskReassignPayload(string Lpn, string FromPos, string ToPos, int CraneNo);

/// <summary>WCS가 보내는 모든 메시지의 본문.</summary>
/// <param name="OccurredAtUtc">설비에서 일이 일어난 시각. 재고 시각은 메시지 처리 시각이 아니라 이 값을 쓴다.</param>
/// <param name="AlarmCode">TaskFailed의 이상 코드.</param>
/// <param name="Reason">TaskFailed, TaskCancelRejected의 사유.</param>
public sealed record TaskReportPayload(DateTime OccurredAtUtc, string? AlarmCode = null, string? Reason = null);

/// <summary>수동 조작 보고의 본문. 작업이 없으므로 메시지의 작업번호에는 <see cref="ManualKey"/>를 쓴다.</summary>
/// <param name="Position">꺼내거나 넣은 셀.</param>
public sealed record ManualMovePayload(DateTime OccurredAtUtc, string Lpn, string Position)
{
    /// <summary>크레인별로 같은 값이라 보고가 일어난 순서대로 처리된다.</summary>
    public static string ManualKey(int craneNo) => $"MANUAL-{craneNo}";
}
