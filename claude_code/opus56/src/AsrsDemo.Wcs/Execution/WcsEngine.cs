using AsrsDemo.Contracts.Messages;
using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Contracts.Stations;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Wcs.Dispatching;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.Wcs.Execution;

/// <summary>시뮬레이션 시간 1초마다 입고대를 채우고 쉬는 크레인에 작업을 준다. 작업을 끝낸 크레인은 기다리지 않고 바로 이어서 한다.</summary>
internal sealed class WcsEngine : IHostedService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan EventLogRetention = TimeSpan.FromDays(30);
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromDays(1);

    private readonly CraneFleet _fleet;
    private readonly IReadOnlyList<CraneController> _cranes;
    private readonly IStationDriver _stations;
    private readonly StationCoordinator _coordinator;
    private readonly IDbContextFactory<AsrsDbContext> _contextFactory;
    private readonly ISimulationClock _clock;
    private readonly ILogger<WcsEngine> _logger;
    private DateTime _nextCleanup;
    private volatile bool _isStopped;

    public WcsEngine(
        CraneFleet fleet,
        IStationDriver stations,
        IDbContextFactory<AsrsDbContext> contextFactory,
        IDispatchPolicy dispatchPolicy,
        ISimulationClock clock,
        ILoggerFactory loggerFactory)
    {
        _stations = stations;
        _contextFactory = contextFactory;
        _clock = clock;
        _logger = loggerFactory.CreateLogger<WcsEngine>();
        _coordinator = new StationCoordinator(
            stations, contextFactory, dispatchPolicy, clock, loggerFactory.CreateLogger<StationCoordinator>());
        _fleet = fleet;
        _cranes = fleet.Controllers;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await FailInterruptedTasksAsync(cancellationToken);
        _fleet.RestoreEmergencyStop();
        foreach (var controller in _cranes)
        {
            await controller.AttachAsync();
        }

        _stations.PalletShipped += OnPalletShipped;
        _nextCleanup = _clock.UtcNow;
        ScheduleNext(_clock.UtcNow);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _isStopped = true;
        _stations.PalletShipped -= OnPalletShipped;
        foreach (var controller in _cranes)
        {
            controller.Detach();
        }

        return Task.CompletedTask;
    }

    private void OnPalletShipped(object? sender, PalletShippedEvent e) =>
        _clock.Schedule(e.OccurredAtUtc, () => _coordinator.ReportShippedAsync(e));

    private void ScheduleNext(DateTime dueUtc) => _clock.Schedule(dueUtc, async () =>
    {
        if (_isStopped)
        {
            return;
        }

        // 처리 중 오류가 나도 다음 주기는 계속되도록 먼저 예약한다.
        ScheduleNext(dueUtc + Interval);
        foreach (var controller in _cranes)
        {
            try
            {
                await _coordinator.SyncInboundAsync(controller.CraneNo);
                await controller.ContinueAsync();
            }
            catch (Exception ex)
            {
                // 한 크레인의 오류가 다른 크레인을 멈추지 않게 한다.
                _logger.LogError(ex, "{CraneNo}호기 작업 처리 중 오류가 발생했습니다", controller.CraneNo);
            }
        }

        if (dueUtc >= _nextCleanup)
        {
            _nextCleanup = dueUtc + CleanupInterval;
            await DeleteOldEventLogsAsync(dueUtc - EventLogRetention);
        }
    });

    /// <summary>
    /// 지난 실행에서 끝내지 못한 작업은 실제로 어디까지 진행됐는지 알 수 없으므로 자동으로 이어 하지 않고 오류로 남긴다.
    /// </summary>
    private async Task FailInterruptedTasksAsync(CancellationToken ct)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var interrupted = await db.WorkTasks.Where(t => t.Status == WorkTaskStatus.Executing).ToListAsync(ct);
        foreach (var task in interrupted)
        {
            task.Fail();
            db.SendToWms(
                InterfaceMessageType.TaskFailed, task.TaskNo,
                new TaskReportPayload(_clock.UtcNow, Reason: "실행 중에 프로그램이 종료됐습니다."), _clock.UtcNow);
            _logger.LogWarning("중단된 작업이 있어 {CraneNo}호기를 자동 가동하지 않습니다: {TaskNo}", task.CraneNo, task.TaskNo);
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task DeleteOldEventLogsAsync(DateTime before)
    {
        await using var db = await _contextFactory.CreateDbContextAsync();
        var deleted = await db.CraneEventLogs.Where(e => e.OccurredAt < before).ExecuteDeleteAsync();
        if (deleted > 0)
        {
            _logger.LogInformation("보관 기간이 지난 크레인 이력 {Count}건을 삭제했습니다", deleted);
        }
    }
}
