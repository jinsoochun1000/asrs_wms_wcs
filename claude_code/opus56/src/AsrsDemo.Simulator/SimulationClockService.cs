using Microsoft.Extensions.Hosting;

namespace AsrsDemo.Simulator;

/// <summary>프로그램이 실행되는 동안 시계를 실제 시간에 맞춰 진행시킨다.</summary>
internal sealed class SimulationClockService(SimulationClock clock) : BackgroundService
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TickInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await clock.TickAsync();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 정상 종료
        }
    }
}
