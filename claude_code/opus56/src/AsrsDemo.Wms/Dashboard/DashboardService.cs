using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Wms.Kpi;
using Microsoft.EntityFrameworkCore;

namespace AsrsDemo.Wms.Dashboard;

/// <param name="LoadedCells">화물이 있는 셀(적재 + 출고예약).</param>
public sealed record AisleFill(int Aisle, int TotalCells, int LoadedCells, int BlockedCells, int WaitingTasks)
{
    public double FillRate => TotalCells == 0 ? 0 : (double)LoadedCells / TotalCells;
}

/// <summary>현지 시각으로 <paramref name="Hour"/>시부터 한 시간 동안 완료한 파렛트 수.</summary>
public sealed record HourlyThroughput(int Hour, int Inbound, int Outbound);

/// <param name="Date">금일로 본 현지 날짜(시뮬레이션 시각 기준).</param>
/// <param name="RecentKpi">최근 <see cref="DashboardService.KpiWindow"/> 동안의 KPI.</param>
/// <param name="DualCycles">금일 입고와 출고를 한 사이클로 묶어 끝낸 횟수.</param>
public sealed record DashboardData(
    DateTime Date,
    IReadOnlyList<AisleFill> Aisles,
    IReadOnlyList<HourlyThroughput> Hourly,
    int Relocations,
    int DualCycles,
    int WaitingTasks,
    int ExecutingTasks,
    KpiValues RecentKpi)
{
    public int TotalCells => Aisles.Sum(a => a.TotalCells);

    public int LoadedCells => Aisles.Sum(a => a.LoadedCells);

    public double FillRate => TotalCells == 0 ? 0 : (double)LoadedCells / TotalCells;

    public int Inbound => Hourly.Sum(h => h.Inbound);

    public int Outbound => Hourly.Sum(h => h.Outbound);
}

public sealed class DashboardService(IDbContextFactory<AsrsDbContext> contextFactory, ISimulationClock clock)
{
    private const int HoursPerDay = 24;

    /// <summary>운영 KPI를 집계하는 최근 시뮬레이션 시간.</summary>
    public static TimeSpan KpiWindow { get; } = TimeSpan.FromHours(1);

    public async Task<DashboardData> GetAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var date = now.ToLocalTime().Date;
        var (from, to) = (date.ToUniversalTime(), date.AddDays(1).ToUniversalTime());
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var cells = await db.Locations.AsNoTracking()
            .GroupBy(l => l.Aisle)
            .Select(g => new
            {
                Aisle = g.Key,
                Total = g.Count(),
                Loaded = g.Count(l => l.Status == LocationStatus.Occupied || l.Status == LocationStatus.OutReserved),
                Blocked = g.Count(l => l.IsBlocked),
            })
            .OrderBy(a => a.Aisle)
            .ToListAsync(ct);
        var active = await db.WorkTasks.AsNoTracking()
            .Where(t => t.Status == WorkTaskStatus.Sent || t.Status == WorkTaskStatus.Queued || t.Status == WorkTaskStatus.Executing)
            .GroupBy(t => new { t.CraneNo, IsExecuting = t.Status == WorkTaskStatus.Executing })
            .Select(g => new { g.Key.CraneNo, g.Key.IsExecuting, Count = g.Count() })
            .ToListAsync(ct);
        var moves = await db.StockTransactions.AsNoTracking()
            .Where(t => t.CreatedAt >= from && t.CreatedAt < to && t.TxType != StockTransactionType.Initial)
            .Select(t => new { t.TxType, t.CreatedAt })
            .ToListAsync(ct);
        var dualCycles = await db.WorkTasks.CountAsync(
            t => t.TaskType == WorkTaskType.Outbound && t.PairTaskNo != null && t.CompletedAt >= from && t.CompletedAt < to, ct);

        var byHour = moves.CountBy(m => (m.TxType, m.CreatedAt.ToLocalTime().Hour)).ToDictionary();
        return new DashboardData(
            date,
            [.. cells.Select(c => new AisleFill(
                c.Aisle, c.Total, c.Loaded, c.Blocked, active.Where(t => t.CraneNo == c.Aisle && !t.IsExecuting).Sum(t => t.Count)))],
            [.. Enumerable.Range(0, HoursPerDay).Select(hour => new HourlyThroughput(
                hour,
                byHour.GetValueOrDefault((StockTransactionType.Inbound, hour)),
                byHour.GetValueOrDefault((StockTransactionType.Outbound, hour))))],
            moves.Count(m => m.TxType == StockTransactionType.Relocation),
            dualCycles,
            active.Where(t => !t.IsExecuting).Sum(t => t.Count),
            active.Where(t => t.IsExecuting).Sum(t => t.Count),
            await KpiCalculator.CalculateAsync(db, now - KpiWindow, now, ct));
    }
}
