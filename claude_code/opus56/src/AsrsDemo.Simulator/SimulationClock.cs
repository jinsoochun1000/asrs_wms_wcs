using AsrsDemo.Contracts.Simulation;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.Simulator;

/// <summary>
/// 예약된 일을 시각순으로 처리하며 흐르는 시계. 실시간으로는 <see cref="TickAsync"/>를 반복 호출하고,
/// 화면 없이 빠르게 돌릴 때는 <see cref="AdvanceToAsync"/>로 원하는 시각까지 건너뛴다.
/// </summary>
public sealed class SimulationClock(TimeProvider timeProvider, ILogger<SimulationClock> logger) : ISimulationClock, ISimulationControl
{
    // PC 절전이나 긴 멈춤 뒤에 밀린 시간을 한꺼번에 따라잡지 않도록 한 번에 흐르는 실제 시간을 제한한다.
    private static readonly TimeSpan MaxRealTimePerTick = TimeSpan.FromSeconds(1);

    private readonly Lock _lock = new();
    private readonly PriorityQueue<ScheduledAction, (DateTime Due, long Order)> _queue = new();
    private DateTime _time = DateTime.UnixEpoch;
    private long _lastTick = timeProvider.GetTimestamp();
    private long _nextOrder;
    private int _speed = 1;
    private bool _isPaused;
    private bool _isAdvancing;

    public DateTime UtcNow
    {
        get
        {
            lock (_lock)
            {
                return GetCurrentTime();
            }
        }
    }

    public int Speed
    {
        get
        {
            lock (_lock)
            {
                return _speed;
            }
        }
    }

    public bool IsPaused
    {
        get
        {
            lock (_lock)
            {
                return _isPaused;
            }
        }
    }

    public IDisposable Schedule(DateTime dueUtc, Func<Task> action)
    {
        EnsureUtc(dueUtc);
        var scheduled = new ScheduledAction(action);
        lock (_lock)
        {
            var now = GetCurrentTime();
            _queue.Enqueue(scheduled, (dueUtc > now ? dueUtc : now, _nextOrder++));
        }

        return scheduled;
    }

    public void SetSpeed(int speed)
    {
        if (!ISimulationControl.Speeds.Contains(speed))
        {
            throw new ArgumentOutOfRangeException(nameof(speed), speed, "지원하지 않는 배속입니다.");
        }

        lock (_lock)
        {
            CommitElapsedTime();
            _speed = speed;
        }

        logger.LogInformation("시뮬레이션 배속 변경: ×{Speed}", speed);
    }

    public void Pause()
    {
        lock (_lock)
        {
            CommitElapsedTime();
            _isPaused = true;
        }

        logger.LogInformation("시뮬레이션 일시정지");
    }

    public void Resume()
    {
        lock (_lock)
        {
            _lastTick = timeProvider.GetTimestamp();
            _isPaused = false;
        }

        logger.LogInformation("시뮬레이션 재개");
    }

    /// <summary>시작 시각을 정한다. 예약된 일이 없을 때만 부를 수 있다.</summary>
    public void Reset(DateTime startUtc)
    {
        EnsureUtc(startUtc);
        lock (_lock)
        {
            if (_isAdvancing || _queue.Count > 0)
            {
                throw new InvalidOperationException("예약된 일이 있어 시뮬레이션 시각을 바꿀 수 없습니다.");
            }

            _time = startUtc;
            _lastTick = timeProvider.GetTimestamp();
        }
    }

    /// <summary>마지막 호출 이후 흐른 실제 시간 × 배속만큼 진행한다. 일시정지 중이면 아무것도 하지 않는다.</summary>
    public Task TickAsync()
    {
        DateTime target;
        lock (_lock)
        {
            if (_isPaused)
            {
                return Task.CompletedTask;
            }

            target = _time + GetElapsedSimulationTime();
            _lastTick = timeProvider.GetTimestamp();
        }

        return AdvanceAsync(target, stopWhenPaused: true);
    }

    /// <summary>실제 시간과 무관하게 <paramref name="targetUtc"/>까지 진행한다.</summary>
    public Task AdvanceToAsync(DateTime targetUtc)
    {
        EnsureUtc(targetUtc);
        return AdvanceAsync(targetUtc, stopWhenPaused: false);
    }

    private async Task AdvanceAsync(DateTime target, bool stopWhenPaused)
    {
        lock (_lock)
        {
            if (_isAdvancing)
            {
                throw new InvalidOperationException("시뮬레이션 시계는 한 곳에서만 진행시킬 수 있습니다.");
            }

            _isAdvancing = true;
        }

        while (TakeNext(target, stopWhenPaused) is { } next)
        {
            try
            {
                await next.RunAsync();
            }
            catch (Exception ex)
            {
                // 한 작업의 실패로 시계 전체가 멈추지 않게 한다.
                logger.LogError(ex, "예약된 시뮬레이션 작업에서 오류가 발생했습니다");
            }
        }
    }

    /// <summary>다음에 실행할 일을 꺼내고 시각을 맞춘다. 더 없으면 목표 시각까지 보내고 null을 돌려준다.</summary>
    private ScheduledAction? TakeNext(DateTime target, bool stopWhenPaused)
    {
        lock (_lock)
        {
            if (!(stopWhenPaused && _isPaused))
            {
                DiscardCancelled();
                if (_queue.TryPeek(out var next, out var key) && key.Due <= target)
                {
                    _queue.Dequeue();
                    _time = key.Due;
                    return next;
                }

                _time = target > _time ? target : _time;
            }

            _isAdvancing = false;
            return null;
        }
    }

    private DateTime GetCurrentTime()
    {
        if (_isAdvancing || _isPaused)
        {
            return _time;
        }

        // 화면이 부드럽게 움직이도록 두 진행 사이의 시각도 계산하되, 아직 처리하지 않은 일의 시각은 넘지 않는다.
        var now = _time + GetElapsedSimulationTime();
        DiscardCancelled();
        return _queue.TryPeek(out _, out var key) && key.Due < now ? key.Due : now;
    }

    private TimeSpan GetElapsedSimulationTime()
    {
        var real = timeProvider.GetElapsedTime(_lastTick);
        return (real < MaxRealTimePerTick ? real : MaxRealTimePerTick) * _speed;
    }

    private void CommitElapsedTime()
    {
        if (!_isAdvancing)
        {
            _time = GetCurrentTime();
            _lastTick = timeProvider.GetTimestamp();
        }
    }

    private void DiscardCancelled()
    {
        while (_queue.TryPeek(out var next, out _) && next.IsCancelled)
        {
            _queue.Dequeue();
        }
    }

    private static void EnsureUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException($"시뮬레이션 시각은 UTC여야 합니다: {value:O} ({value.Kind})", nameof(value));
        }
    }

    private sealed class ScheduledAction(Func<Task> action) : IDisposable
    {
        private volatile bool _isCancelled;

        public bool IsCancelled => _isCancelled;

        public void Dispose() => _isCancelled = true;

        public Task RunAsync() => _isCancelled ? Task.CompletedTask : action();
    }
}
