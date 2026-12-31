using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Domain.Cranes;

namespace AsrsDemo.Wcs.Execution;

/// <summary>크레인 가동률 = (이동 + 포크 동작 시간) ÷ (전체 시간 − Offline 시간).</summary>
internal sealed class UtilizationMeter(CraneStatus initial)
{
    private readonly Lock _lock = new();
    private CraneStatus _last = initial;
    private TimeSpan _busy;
    private TimeSpan _online;

    /// <summary>상태나 모드가 바뀔 때마다 부른다.</summary>
    public void Record(CraneStatus status)
    {
        lock (_lock)
        {
            var elapsed = GetElapsed(status.ReportedAtUtc);
            _online += _last.Mode == CraneMode.Offline ? TimeSpan.Zero : elapsed;
            _busy += IsBusy(_last) ? elapsed : TimeSpan.Zero;
            _last = status;
        }
    }

    public double GetRate(DateTime now)
    {
        lock (_lock)
        {
            var elapsed = GetElapsed(now);
            var online = _online + (_last.Mode == CraneMode.Offline ? TimeSpan.Zero : elapsed);
            var busy = _busy + (IsBusy(_last) ? elapsed : TimeSpan.Zero);
            return online == TimeSpan.Zero ? 0 : busy / online;
        }
    }

    private TimeSpan GetElapsed(DateTime now) => now > _last.ReportedAtUtc ? now - _last.ReportedAtUtc : TimeSpan.Zero;

    // 자동 작업 중 명령 사이에는 상태가 유지되지만 다음 명령이 같은 시각에 이어지므로 시간은 더해지지 않는다.
    private static bool IsBusy(CraneStatus status) => status is
    {
        Mode: not CraneMode.Offline,
        State: CraneState.MovingToSource or CraneState.Loading or CraneState.MovingToDest or CraneState.Unloading,
    };
}
