namespace AsrsDemo.Contracts.Cranes;

public enum CraneEventType
{
    CommandCompleted,

    /// <summary>
    /// 명령이 이상으로 끝났다. 포크 이상(E201)만 크레인이 Fault로 멈추고,
    /// 이중입고·공출고·과중량은 포크를 되돌린 뒤 다음 명령을 받을 수 있다.
    /// </summary>
    FaultOccurred,

    StateChanged,
}

/// <param name="CommandId">관련 명령. 명령과 무관한 상태 변경이면 null.</param>
/// <param name="AlarmCode">이상 이벤트의 코드(<see cref="CraneAlarmCodes"/>). 그 외에는 null.</param>
/// <param name="Status">이벤트 발생 시점의 크레인 상태.</param>
public sealed record CraneEvent(
    CraneEventType Type,
    Guid? CommandId,
    string? AlarmCode,
    CraneStatus Status);
