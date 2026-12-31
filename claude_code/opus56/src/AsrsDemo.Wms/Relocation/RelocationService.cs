using AsrsDemo.Contracts.Messages;
using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Items;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Infrastructure.Settings;
using AsrsDemo.Wms.Orders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AsrsDemo.Wms.Relocation;

/// <summary>
/// 재배치(5.3): 쉬는 크레인마다 A 구역 밖의 A급 파렛트 하나를 같은 동의 A 구역 빈 셀로 옮기는 작업을 만든다.
/// A 구역이 차거나 옮길 파렛트가 없으면 멈춘다.
/// </summary>
public sealed class RelocationService(
    IDbContextFactory<AsrsDbContext> contextFactory,
    IOptions<WarehouseLayout> layout,
    IOptions<CraneSpec> craneSpec,
    ISimulationClock clock,
    ILogger<RelocationService> logger) : IHostedService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    private readonly TravelTimeCalculator _travelTime = new(craneSpec.Value, layout.Value);
    private volatile bool _isStopped;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        ScheduleNext(clock.UtcNow + Interval);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _isStopped = true;
        return Task.CompletedTask;
    }

    private void ScheduleNext(DateTime dueUtc) => clock.Schedule(dueUtc, async () =>
    {
        if (_isStopped)
        {
            return;
        }

        // 처리 중 오류가 나도 다음 주기는 계속되도록 먼저 예약한다.
        ScheduleNext(dueUtc + Interval);
        await PlanAsync();
    });

    private async Task PlanAsync()
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var policy = await db.LoadSettingsAsync<PolicySettings>(SettingRows.PolicySection, CancellationToken.None);
        if (!policy.Relocation || (await GetIdleAislesAsync(db)).Count == 0)
        {
            return;
        }

        // 그 사이 등록된 오더와 겹치지 않도록 쓰기 트랜잭션 안에서 다시 확인한다.
        await using var transaction = await db.Database.BeginTransactionAsync();
        var numbers = await NumberIssuer.CreateAsync(db, clock.UtcNow.ToLocalTime(), CancellationToken.None);
        foreach (var aisle in await GetIdleAislesAsync(db))
        {
            if (await FindBestMoveAsync(db, aisle) is not var (pallet, from, to))
            {
                continue;
            }

            from.ReserveOutbound();
            to.ReserveInbound();
            var task = new WorkTask(
                numbers.NextTaskNo(), WorkTaskType.Relocation, null, null, pallet.Lpn,
                from.LocationCode, to.LocationCode, aisle, WorkOrder.MinPriority, clock.UtcNow);
            task.MarkSent();
            db.Add(task);
            db.SendToWcs(
                InterfaceMessageType.TaskCreate, task.TaskNo,
                new TaskCreatePayload(task.TaskType, task.Lpn, task.FromPos, task.ToPos, aisle, task.Priority), clock.UtcNow);
            logger.LogInformation("재배치 지시: {TaskNo} {Lpn} {From} → {To}", task.TaskNo, task.Lpn, task.FromPos, task.ToPos);
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    /// <summary>크레인이 쉬고 있고 끝나지 않은 작업이 하나도 없는 동.</summary>
    private static Task<List<int>> GetIdleAislesAsync(AsrsDbContext db) =>
        db.Cranes
            .Where(c => c.Mode == CraneMode.Auto && c.State == CraneState.Idle && c.CurrentTaskNo == null && c.LoadedLpn == null
                && !db.WorkTasks.Any(t => t.CraneNo == c.CraneNo
                    && t.Status != WorkTaskStatus.Completed && t.Status != WorkTaskStatus.Cancelled))
            .Select(c => c.CraneNo)
            .Order()
            .ToListAsync();

    /// <summary>입출고대까지의 이동시간이 가장 많이 줄어드는 조합.</summary>
    private async Task<(Pallet Pallet, Location From, Location To)?> FindBestMoveAsync(AsrsDbContext db, int aisle)
    {
        var targets = (await db.Locations
                .Where(l => l.Aisle == aisle && l.Zone == AbcClass.A && l.Status == LocationStatus.Empty && !l.IsBlocked)
                .ToListAsync())
            .OrderBy(GetTravelSeconds).ThenBy(l => l.LocationCode, StringComparer.Ordinal)
            .ToList();
        if (targets.Count == 0)
        {
            return null;
        }

        var sources = await (
            from pallet in db.Pallets
            where pallet.PositionType == PalletPositionType.Rack && !pallet.HoldFlag
            join item in db.Items on pallet.ItemCode equals item.ItemCode
            where item.AbcClass == AbcClass.A
            join cell in db.Locations on pallet.LocationCode equals cell.LocationCode
            where cell.Aisle == aisle && cell.Zone != AbcClass.A && cell.Status == LocationStatus.Occupied && !cell.IsBlocked
            select new { Pallet = pallet, Cell = cell, item.HeightClass }).ToListAsync();
        var best = sources
            .Select(s => (s.Pallet, From: s.Cell, To: targets.Find(t => t.Fits(s.Pallet.Weight, s.HeightClass))))
            .Where(m => m.To is not null)
            .OrderByDescending(m => Math.Round(GetTravelSeconds(m.From) - GetTravelSeconds(m.To!), 9))
            .ThenBy(m => m.Pallet.Lpn, StringComparer.Ordinal)
            .FirstOrDefault();
        return best.To is null ? null : (best.Pallet, best.From, best.To);
    }

    private double GetTravelSeconds(Location cell) =>
        _travelTime.GetTravelSeconds(CranePosition.Station, new CranePosition(cell.Bay, cell.Level));
}
