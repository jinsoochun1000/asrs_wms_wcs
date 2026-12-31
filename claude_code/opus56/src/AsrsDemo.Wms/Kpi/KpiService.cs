using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AsrsDemo.Wms.Kpi;

/// <summary>13장의 KPI. 크레인 가동률은 WCS가 따로 제공한다. 재배치는 처리량과 완료시간에 넣지 않는다.</summary>
/// <param name="PalletsPerHour">시뮬레이션 시간 1시간에 처리한 파렛트.</param>
/// <param name="AverageLeadTime">작업을 만든 뒤 완료할 때까지의 평균 시간(대기 포함).</param>
/// <param name="DualCommandRatio">입출고 작업 중 복합 동작으로 묶여 처리된 비율(0~1).</param>
/// <param name="TravelDistanceMeters">크레인 누적 주행거리의 합. 기간과 무관하다.</param>
/// <param name="FillRate">지금의 적재율(0~1).</param>
public sealed record KpiValues(
    int Inbound,
    int Outbound,
    double PalletsPerHour,
    TimeSpan AverageLeadTime,
    TimeSpan Percentile95LeadTime,
    double DualCommandRatio,
    double TravelDistanceMeters,
    double FillRate)
{
    public int Completed => Inbound + Outbound;
}

public static class KpiCalculator
{
    private const double Percentile = 0.95;

    /// <param name="fromUtc">집계 시작. 이때부터 <paramref name="toUtc"/>까지 완료된 작업만 센다.</param>
    public static async Task<KpiValues> CalculateAsync(AsrsDbContext db, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default)
    {
        var tasks = await db.WorkTasks.AsNoTracking()
            .Where(t => t.Status == WorkTaskStatus.Completed && t.TaskType != WorkTaskType.Relocation
                && t.CompletedAt >= fromUtc && t.CompletedAt <= toUtc)
            .Select(t => new { t.TaskType, t.CreatedAt, t.CompletedAt, IsPaired = t.PairTaskNo != null })
            .ToListAsync(ct);
        var leadTimes = tasks.Select(t => t.CompletedAt!.Value - t.CreatedAt).Order().ToList();
        var cells = await db.Locations.CountAsync(ct);
        var loaded = await db.Locations.CountAsync(
            l => l.Status == LocationStatus.Occupied || l.Status == LocationStatus.OutReserved, ct);
        return new KpiValues(
            tasks.Count(t => t.TaskType == WorkTaskType.Inbound),
            tasks.Count(t => t.TaskType == WorkTaskType.Outbound),
            toUtc > fromUtc ? tasks.Count / (toUtc - fromUtc).TotalHours : 0,
            leadTimes.Count == 0 ? TimeSpan.Zero : TimeSpan.FromTicks((long)leadTimes.Average(t => t.Ticks)),
            GetPercentile(leadTimes),
            tasks.Count == 0 ? 0 : (double)tasks.Count(t => t.IsPaired) / tasks.Count,
            await db.Cranes.SumAsync(c => c.TotalDistance, ct),
            cells == 0 ? 0 : (double)loaded / cells);
    }

    /// <summary>작은 값부터 세어 95%째 되는 실제 값(nearest-rank).</summary>
    public static TimeSpan GetPercentile(IReadOnlyList<TimeSpan> sorted) =>
        sorted.Count == 0 ? TimeSpan.Zero : sorted[(int)Math.Ceiling(Percentile * sorted.Count) - 1];
}
