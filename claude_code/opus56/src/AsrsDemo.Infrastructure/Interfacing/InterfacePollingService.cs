using AsrsDemo.Contracts.Simulation;
using Microsoft.Extensions.Hosting;

namespace AsrsDemo.Infrastructure.Interfacing;

/// <summary>시뮬레이션 시간 1초마다 양방향 인터페이스 테이블을 확인한다.</summary>
internal sealed class InterfacePollingService(ISimulationClock clock, IEnumerable<IInterfacePump> pumps) : IHostedService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private readonly CancellationTokenSource _stopping = new();

    public Task StartAsync(CancellationToken cancellationToken)
    {
        ScheduleNext(clock.UtcNow);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => _stopping.CancelAsync();

    private void ScheduleNext(DateTime dueUtc) => clock.Schedule(dueUtc, async () =>
    {
        if (_stopping.IsCancellationRequested)
        {
            return;
        }

        // 처리 중 오류가 나도 다음 확인은 계속되도록 먼저 예약한다.
        ScheduleNext(dueUtc + Interval);
        try
        {
            foreach (var pump in pumps)
            {
                await pump.ProcessPendingAsync(_stopping.Token);
            }
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            // 정상 종료. 처리하던 메시지는 롤백되어 다음 실행 때 다시 처리된다.
        }
    });
}
