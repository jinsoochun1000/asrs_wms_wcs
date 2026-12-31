using AsrsDemo.Contracts.Simulation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.Infrastructure.Persistence;

/// <summary>시뮬레이션 시각을 주기적으로, 그리고 종료할 때 DB에 저장한다.</summary>
public sealed class SimulationTimeSaver(
    ISimulationClock clock, IDbContextFactory<AsrsDbContext> contextFactory, ILogger<SimulationTimeSaver> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    private DateTime _saved;
    private volatile bool _isDisabled;

    /// <summary>데이터를 초기화한 뒤 다시 시작할 때까지 더 저장하지 않는다.</summary>
    public void Disable() => _isDisabled = true;

    public void Enable() => _isDisabled = false;

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await SaveAsync();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await SaveAsync();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 정상 종료. 마지막 시각은 StopAsync에서 저장한다.
        }
    }

    private async Task SaveAsync()
    {
        var now = clock.UtcNow;
        if (_isDisabled || now == _saved)
        {
            return;
        }

        try
        {
            await using var db = await contextFactory.CreateDbContextAsync();
            await db.SaveSimulationTimeAsync(now, CancellationToken.None);
            _saved = now;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "시뮬레이션 시각을 저장하지 못했습니다. 다음 주기에 다시 시도합니다");
        }
    }
}
