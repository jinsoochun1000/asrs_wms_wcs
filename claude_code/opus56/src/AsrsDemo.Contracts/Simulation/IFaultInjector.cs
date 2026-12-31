namespace AsrsDemo.Contracts.Simulation;

/// <summary>시연용으로 가상 설비에 이상을 일으킨다. 실제 설비 드라이버에는 없는 기능이다.</summary>
public interface IFaultInjector
{
    /// <summary>일으킬 수 있는 이상 코드.</summary>
    static IReadOnlyList<string> Codes { get; } =
    [
        Cranes.CraneAlarmCodes.DoubleStorage,
        Cranes.CraneAlarmCodes.EmptyRetrieval,
        Cranes.CraneAlarmCodes.ForkTimeout,
        Cranes.CraneAlarmCodes.Overweight,
        Cranes.CraneAlarmCodes.LinkLost,
    ];

    /// <summary>통신 끊김은 바로, 나머지는 해당하는 다음 포크 동작에서 일어난다.</summary>
    void Inject(int craneNo, string alarmCode);

    /// <summary>끊었던 통신을 다시 연결한다. 끊기지 않았으면 아무 일도 하지 않는다.</summary>
    void RestoreLink(int craneNo);
}
