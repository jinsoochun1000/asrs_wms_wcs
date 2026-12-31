namespace AsrsDemo.Contracts.Cranes;

/// <summary>크레인이 보고하는 이상 코드(8장).</summary>
public static class CraneAlarmCodes
{
    /// <summary>이중입고: 하역할 셀에 이미 화물이 있음.</summary>
    public const string DoubleStorage = "E101";

    /// <summary>공출고: 적재할 셀이 비어 있음.</summary>
    public const string EmptyRetrieval = "E102";

    /// <summary>포크 동작 시간 초과.</summary>
    public const string ForkTimeout = "E201";

    /// <summary>과중량.</summary>
    public const string Overweight = "E202";

    /// <summary>통신 끊김: 상태 수신이 5초 이상 없음. WCS가 판단한다.</summary>
    public const string LinkLost = "E301";

    /// <summary>작업자가 누른 비상정지.</summary>
    public const string EmergencyStop = "E901";
}
