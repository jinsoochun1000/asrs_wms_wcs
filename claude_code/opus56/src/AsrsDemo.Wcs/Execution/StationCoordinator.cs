using AsrsDemo.Contracts.Messages;
using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Contracts.Stations;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Wcs.Dispatching;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.Wcs.Execution;

/// <summary>입고대에 파렛트를 부르고 돌려보내며, 출고대 반출을 WMS에 알린다.</summary>
internal sealed class StationCoordinator(
    IStationDriver stations,
    IDbContextFactory<AsrsDbContext> contextFactory,
    IDispatchPolicy dispatchPolicy,
    ISimulationClock clock,
    ILogger<StationCoordinator> logger)
{
    /// <summary>취소된 파렛트를 돌려보내고, 빈자리만큼 다음 입고 파렛트를 우선순위 순으로 부른다.</summary>
    public async Task SyncInboundAsync(int aisle)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        // 멈춘 작업의 파렛트도 작업자가 어떻게 할지 고를 때까지 입고대에 둔다.
        var active = await db.WorkTasks.AsNoTracking()
            .Where(t => t.CraneNo == aisle && t.TaskType == WorkTaskType.Inbound
                && (t.Status == WorkTaskStatus.Queued || t.Status == WorkTaskStatus.Executing || t.Status == WorkTaskStatus.Error))
            .ToListAsync();

        foreach (var lpn in stations.GetInbound(aisle).Except(active.Select(t => t.Lpn)).ToList())
        {
            stations.ReturnInbound(aisle, lpn);
            logger.LogInformation("입고대 반려: {Aisle}동 {Lpn}", aisle, lpn);
        }

        var arrived = stations.GetInbound(aisle);
        var waiting = active.Where(t => t.Status == WorkTaskStatus.Queued && !arrived.Contains(t.Lpn)).ToList();
        while (stations.GetInbound(aisle).Count < stations.BufferCapacity && dispatchPolicy.Select(waiting, clock.UtcNow) is { } next)
        {
            waiting.Remove(next);
            var weight = await db.Pallets.Where(p => p.Lpn == next.Lpn).Select(p => p.Weight).SingleAsync();
            // 보고를 먼저 저장한다. 저장에 실패하면 부르지 않은 채로 남아 다음 주기에 다시 시도한다.
            Report(db, InterfaceMessageType.PalletArrived, next.TaskNo, clock.UtcNow);
            await db.SaveChangesAsync();
            if (!stations.TryCallInbound(aisle, next.Lpn, weight))
            {
                throw new InvalidOperationException($"{aisle}동 입고대에 파렛트 {next.Lpn}을(를) 놓을 수 없습니다.");
            }
        }
    }

    public async Task ReportShippedAsync(PalletShippedEvent shipped)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var taskNo = await db.WorkTasks
            .Where(t => t.Lpn == shipped.Lpn && t.TaskType == WorkTaskType.Outbound && t.Status == WorkTaskStatus.Completed)
            .Select(t => t.TaskNo)
            .SingleAsync();
        Report(db, InterfaceMessageType.PalletShipped, taskNo, shipped.OccurredAtUtc);
        await db.SaveChangesAsync();
    }

    private void Report(AsrsDbContext db, InterfaceMessageType type, string taskNo, DateTime occurredAt) =>
        db.SendToWms(type, taskNo, new TaskReportPayload(occurredAt), clock.UtcNow);
}
