using AsrsDemo.Contracts.Simulation;

namespace AsrsDemo.Tests;

/// <summary>흐르지 않는 시계.</summary>
internal sealed class FixedClock(DateTime utcNow) : ISimulationClock
{
    /// <summary>데모 데이터의 기준 시각(2026-01-01 09:00 한국 시간).</summary>
    public static FixedClock AtDemoStart { get; } = new(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

    public DateTime UtcNow => utcNow;

    public IDisposable Schedule(DateTime dueUtc, Func<Task> action) => throw new NotSupportedException();
}

/// <summary>테스트가 직접 흘려보내는 실제 시간.</summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private long _ticks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => _ticks;

    public void Advance(TimeSpan time) => _ticks += time.Ticks;
}
