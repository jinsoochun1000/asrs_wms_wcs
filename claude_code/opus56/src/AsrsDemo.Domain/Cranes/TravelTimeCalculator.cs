using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Domain.Cranes;

/// <summary>이동시간 계산(7.2). 할당 정책, ABC 구역, 시뮬레이터가 모두 이 클래스를 사용한다.</summary>
public sealed class TravelTimeCalculator(CraneSpec spec, WarehouseLayout layout)
{
    private const double SecondsPerMinute = 60;

    /// <summary>주행과 승강을 동시에 하므로 둘 중 긴 시간(초)이다.</summary>
    public double GetTravelSeconds(CranePosition from, CranePosition to) =>
        Math.Max(GetHorizontalSeconds(from.Bay, to.Bay), GetVerticalSeconds(from.Level, to.Level));

    public double GetHorizontalSeconds(double fromBay, double toBay) => GetHorizontalMotion(fromBay, toBay).DurationSeconds;

    public double GetVerticalSeconds(double fromLevel, double toLevel) => GetVerticalMotion(fromLevel, toLevel).DurationSeconds;

    public AxisMotion GetHorizontalMotion(double fromBay, double toBay) => new(
        Math.Abs(toBay - fromBay) * layout.BayPitchMeters,
        spec.TravelSpeedMetersPerMinute / SecondsPerMinute,
        spec.TravelAcceleration);

    public AxisMotion GetVerticalMotion(double fromLevel, double toLevel) => new(
        Math.Abs(toLevel - fromLevel) * layout.LevelPitchMeters,
        spec.LiftSpeedMetersPerMinute / SecondsPerMinute,
        spec.LiftAcceleration);
}
