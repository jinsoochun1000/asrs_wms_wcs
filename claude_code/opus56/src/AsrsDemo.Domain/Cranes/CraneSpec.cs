namespace AsrsDemo.Domain.Cranes;

/// <summary>크레인 동작 사양(7.1).</summary>
public sealed class CraneSpec
{
    public double TravelSpeedMetersPerMinute { get; set; } = 160;
    public double TravelAcceleration { get; set; } = 0.5;
    public double LiftSpeedMetersPerMinute { get; set; } = 60;
    public double LiftAcceleration { get; set; } = 0.5;
    public double ForkExtendSeconds { get; set; } = 3.0;
    public double ForkTransferSeconds { get; set; } = 1.5;
    public double ForkRetractSeconds { get; set; } = 3.0;
    public double MaxLoadKg { get; set; } = 1000;

    public IReadOnlyList<string> Validate()
    {
        (string Name, double Value)[] values =
        [
            ("주행 최고속도(TravelSpeedMetersPerMinute)", TravelSpeedMetersPerMinute),
            ("주행 가속도(TravelAcceleration)", TravelAcceleration),
            ("승강 최고속도(LiftSpeedMetersPerMinute)", LiftSpeedMetersPerMinute),
            ("승강 가속도(LiftAcceleration)", LiftAcceleration),
            ("포크 전진 시간(ForkExtendSeconds)", ForkExtendSeconds),
            ("이재 시간(ForkTransferSeconds)", ForkTransferSeconds),
            ("포크 후진 시간(ForkRetractSeconds)", ForkRetractSeconds),
            ("최대 적재 중량(MaxLoadKg)", MaxLoadKg),
        ];

        return [.. values
            .Where(v => !double.IsFinite(v.Value) || v.Value <= 0)
            .Select(v => $"{v.Name}은(는) 0보다 커야 합니다. 현재 값: {v.Value}")];
    }
}
