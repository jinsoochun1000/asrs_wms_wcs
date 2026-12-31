using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Simulator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace AsrsDemo.Tests;

public class SimulationClockTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private readonly ManualTimeProvider _real = new();
    private readonly SimulationClock _clock;

    public SimulationClockTests()
    {
        _clock = new SimulationClock(_real, NullLogger<SimulationClock>.Instance);
        _clock.Reset(Start);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(20)]
    public async Task Time_runs_at_the_selected_speed(int speed)
    {
        _clock.SetSpeed(speed);

        await RunRealTimeAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(Start.AddSeconds(3 * speed), _clock.UtcNow);
    }

    [Fact]
    public async Task Changing_speed_does_not_jump()
    {
        await RunRealTimeAsync(TimeSpan.FromSeconds(1));
        _real.Advance(TimeSpan.FromMilliseconds(10));
        var before = _clock.UtcNow;

        _clock.SetSpeed(20);

        Assert.Equal(before, _clock.UtcNow);
    }

    [Fact]
    public void Unsupported_speed_is_rejected() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => _clock.SetSpeed(3));

    [Fact]
    public async Task Paused_clock_runs_nothing_and_resumes_from_the_same_time()
    {
        var ran = false;
        _clock.Schedule(Start.AddSeconds(1), () => { ran = true; return Task.CompletedTask; });
        _clock.Pause();

        await RunRealTimeAsync(TimeSpan.FromSeconds(5));
        Assert.Equal((false, Start), (ran, _clock.UtcNow));

        _clock.Resume();
        Assert.Equal(Start, _clock.UtcNow);
        await RunRealTimeAsync(TimeSpan.FromSeconds(1));
        Assert.True(ran);
    }

    [Fact]
    public async Task Actions_run_in_time_order_and_see_their_own_due_time()
    {
        var log = new List<(string, double)>();
        void Add(string name, double seconds) => _clock.Schedule(Start.AddSeconds(seconds), async () =>
        {
            await Task.Yield();
            log.Add((name, (_clock.UtcNow - Start).TotalSeconds));
            if (name == "a")
            {
                Add("late", 0.5);
                Add("next", 1.5);
            }
        });
        Add("c", 2);
        Add("a", 1);
        Add("b", 2);

        await _clock.AdvanceToAsync(Start.AddSeconds(10));

        Assert.Equal([("a", 1), ("late", 1), ("next", 1.5), ("c", 2), ("b", 2)], log);
        Assert.Equal(Start.AddSeconds(10), _clock.UtcNow);
    }

    [Fact]
    public void Displayed_time_never_passes_an_action_that_has_not_run()
    {
        _clock.Schedule(Start.AddMilliseconds(100), () => Task.CompletedTask);

        _real.Advance(TimeSpan.FromMilliseconds(500));

        Assert.Equal(Start.AddMilliseconds(100), _clock.UtcNow);
    }

    [Fact]
    public async Task Cancelled_action_does_not_run_and_a_failing_action_does_not_stop_the_clock()
    {
        var ran = new List<string>();
        _clock.Schedule(Start.AddSeconds(1), () => { ran.Add("cancelled"); return Task.CompletedTask; }).Dispose();
        _clock.Schedule(Start.AddSeconds(2), () => throw new InvalidOperationException("시험"));
        _clock.Schedule(Start.AddSeconds(3), () => { ran.Add("ok"); return Task.CompletedTask; });

        await _clock.AdvanceToAsync(Start.AddSeconds(5));

        Assert.Equal(["ok"], ran);
    }

    [Fact]
    public async Task Long_real_gap_such_as_sleep_is_not_caught_up()
    {
        _real.Advance(TimeSpan.FromHours(8));

        await _clock.TickAsync();

        Assert.Equal(Start.AddSeconds(1), _clock.UtcNow);
    }

    [Fact]
    public async Task Hosted_service_drives_the_clock_in_real_time()
    {
        var services = new ServiceCollection().AddLogging().AddAsrsSimulator();
        await using var provider = services.BuildServiceProvider();
        var clock = provider.GetRequiredService<SimulationClock>();
        clock.Reset(Start);
        clock.SetSpeed(20);
        var fired = new TaskCompletionSource<DateTime>(TaskCreationOptions.RunContinuationsAsynchronously);
        clock.Schedule(Start.AddSeconds(10), () => { fired.SetResult(clock.UtcNow); return Task.CompletedTask; });
        var service = Assert.Single(provider.GetServices<IHostedService>());

        await service.StartAsync(TestContext.Current.CancellationToken);
        var firedAt = await fired.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await service.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(Start.AddSeconds(10), firedAt);
    }

    [Fact]
    public async Task Saved_time_is_restored_but_never_before_the_last_transaction()
    {
        var ct = TestContext.Current.CancellationToken;
        using var database = await TestDatabase.CreateSeededAsync();
        await using var db = database.Open();

        await db.SaveSimulationTimeAsync(Start.AddHours(5), ct);
        Assert.Equal(Start.AddHours(5), await db.GetSimulationTimeAsync(ct));

        await db.SaveSimulationTimeAsync(Start.AddHours(-5), ct);
        Assert.Equal(Start, await db.GetSimulationTimeAsync(ct));
    }

    private async Task RunRealTimeAsync(TimeSpan duration)
    {
        var step = TimeSpan.FromMilliseconds(20);
        for (var elapsed = TimeSpan.Zero; elapsed < duration; elapsed += step)
        {
            _real.Advance(step);
            await _clock.TickAsync();
        }
    }
}
