namespace AsrsDemo.Domain.Cranes;

/// <summary>한 축이 정지 상태에서 출발해 정지할 때까지의 속도 곡선(7.2). 가속과 감속은 같다.</summary>
public readonly record struct AxisMotion
{
    private readonly double _acceleration;
    private readonly double _peakSpeed;
    private readonly double _accelerationSeconds;

    /// <param name="distance">이동 거리(m). 0 이상.</param>
    /// <param name="maxSpeed">최고속도(m/s).</param>
    /// <param name="acceleration">가속도(m/s²).</param>
    public AxisMotion(double distance, double maxSpeed, double acceleration)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(distance);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxSpeed);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(acceleration);

        Distance = distance;
        _acceleration = acceleration;
        // 짧은 거리는 최고속도에 닿기 전에 감속한다(삼각형 속도 곡선).
        _peakSpeed = Math.Min(maxSpeed, Math.Sqrt(distance * acceleration));
        _accelerationSeconds = _peakSpeed / acceleration;
        var cruiseDistance = Math.Max(0, distance - (_peakSpeed * _accelerationSeconds));
        DurationSeconds = distance == 0 ? 0 : (2 * _accelerationSeconds) + (cruiseDistance / _peakSpeed);
    }

    public double Distance { get; }

    public double DurationSeconds { get; }

    /// <summary>출발 후 <paramref name="seconds"/>초 동안 움직인 거리(m).</summary>
    public double DistanceAt(double seconds)
    {
        if (seconds <= 0)
        {
            return 0;
        }

        if (seconds >= DurationSeconds)
        {
            return Distance;
        }

        var remaining = DurationSeconds - seconds;
        if (remaining < _accelerationSeconds)
        {
            return Distance - (0.5 * _acceleration * remaining * remaining);
        }

        return seconds < _accelerationSeconds
            ? 0.5 * _acceleration * seconds * seconds
            : (0.5 * _peakSpeed * _accelerationSeconds) + (_peakSpeed * (seconds - _accelerationSeconds));
    }

    /// <summary>출발 후 <paramref name="seconds"/>초 시점의 속도(m/s).</summary>
    public double SpeedAt(double seconds) =>
        seconds <= 0 || seconds >= DurationSeconds
            ? 0
            : Math.Min(_peakSpeed, _acceleration * Math.Min(seconds, DurationSeconds - seconds));
}
