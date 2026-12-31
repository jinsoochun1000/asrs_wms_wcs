using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.Wms.Integrity;

/// <param name="Detail">비교한 값과, 맞지 않으면 문제가 있는 셀이나 작업.</param>
public sealed record IntegrityCheck(string Name, bool IsPassed, string Detail);

/// <summary>14장의 통합 점검. 작업이 진행 중일 때도 한 시점의 장부를 읽어 검사한다.</summary>
public sealed class IntegrityService(IDbContextFactory<AsrsDbContext> contextFactory, ILogger<IntegrityService> logger)
{
    private const int MaxExamples = 5;

    public async Task<IReadOnlyList<IntegrityCheck>> CheckAsync(CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await db.Database.OpenConnectionAsync(ct);
        var connection = (Microsoft.Data.Sqlite.SqliteConnection)db.Database.GetDbConnection();
        await using var transaction = connection.BeginTransaction(deferred: true);
        await db.Database.UseTransactionAsync(transaction, ct);

        IReadOnlyList<IntegrityCheck> checks =
        [
            await CheckCellsAsync(db, ct),
            await CheckReservationsAsync(db, ct),
            await CheckStockAsync(db, ct),
            await CheckMessagesAsync(db, ct),
        ];
        foreach (var failed in checks.Where(c => !c.IsPassed))
        {
            logger.LogError("무결성 검사 실패: {Name}, {Detail}", failed.Name, failed.Detail);
        }

        return checks;
    }

    private static async Task<IntegrityCheck> CheckCellsAsync(AsrsDbContext db, CancellationToken ct)
    {
        var cells = await db.Locations.AsNoTracking()
            .Where(l => l.Status == LocationStatus.Occupied || l.Status == LocationStatus.OutReserved)
            .Select(l => l.LocationCode).ToListAsync(ct);
        var pallets = await db.Pallets.AsNoTracking()
            .Where(p => p.PositionType == PalletPositionType.Rack)
            .Select(p => p.LocationCode ?? p.Lpn).ToListAsync(ct);
        // 개수가 우연히 같아도 셀이 다르면 잡아낸다.
        var different = cells.Except(pallets).Concat(pallets.Except(cells)).Order().ToList();
        return Create(
            "적재 셀 수 = 랙에 있는 파렛트 수", different, $"적재 셀(적재 + 출고예약) {cells.Count:N0} · 랙 파렛트 {pallets.Count:N0}");
    }

    private static async Task<IntegrityCheck> CheckReservationsAsync(AsrsDbContext db, CancellationToken ct)
    {
        var reserved = await db.Locations.AsNoTracking()
            .Where(l => l.Status == LocationStatus.InReserved || l.Status == LocationStatus.OutReserved)
            .Select(l => new { l.LocationCode, l.Status }).ToListAsync(ct);
        // WCS가 끝냈어도 WMS가 보고를 아직 처리하지 않았으면(최대 1초) 예약이 남아 있는 것이 정상이다.
        var active = await db.WorkTasks.AsNoTracking()
            .Where(t => (t.Status != WorkTaskStatus.Completed && t.Status != WorkTaskStatus.Cancelled)
                || db.WcsToWmsMessages.Any(m => m.TaskNo == t.TaskNo && m.Status == InterfaceMessageStatus.New))
            .Select(t => new { t.TaskType, t.FromPos, t.ToPos }).ToListAsync(ct);
        var destinations = active.Where(t => t.TaskType != WorkTaskType.Outbound).Select(t => t.ToPos).ToHashSet();
        var sources = active.Where(t => t.TaskType != WorkTaskType.Inbound).Select(t => t.FromPos).ToHashSet();
        var orphans = reserved
            .Where(l => !(l.Status == LocationStatus.InReserved ? destinations : sources).Contains(l.LocationCode))
            .Select(l => l.LocationCode).Order().ToList();
        return Create("끝난 작업의 예약이 남아 있지 않음", orphans, $"예약 셀 {reserved.Count:N0} · 주인 없는 예약 {orphans.Count:N0}");
    }

    /// <summary>
    /// 입고는 셀에 넣을 때, 출고는 출고대에 내릴 때 재고가 바뀐다. 따라서 크레인 위의 출고·재배치 화물은 재고에 넣고,
    /// 입고대와 크레인 위의 입고 화물, 출고대의 화물은 넣지 않는다.
    /// </summary>
    private static async Task<IntegrityCheck> CheckStockAsync(AsrsDbContext db, CancellationToken ct)
    {
        var moves = await db.StockTransactions.AsNoTracking()
            .GroupBy(t => t.TxType).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var (initial, inbound, outbound) = (
            moves.GetValueOrDefault(StockTransactionType.Initial),
            moves.GetValueOrDefault(StockTransactionType.Inbound),
            moves.GetValueOrDefault(StockTransactionType.Outbound));
        var rack = await db.Pallets.CountAsync(p => p.PositionType == PalletPositionType.Rack, ct);
        // 랙에 한 번이라도 들어간 화물만 입고 시각이 있다.
        var crane = await db.Pallets.CountAsync(p => p.PositionType == PalletPositionType.Crane && p.InboundAt != null, ct);
        var waiting = await db.Pallets.CountAsync(
            p => p.PositionType == PalletPositionType.InboundStation || (p.PositionType == PalletPositionType.Crane && p.InboundAt == null), ct);
        var expected = initial + inbound - outbound;
        return new IntegrityCheck(
            "초기 재고 + 입고 완료 − 출고 완료 = 현재 재고",
            expected == rack + crane,
            $"{initial:N0} + {inbound:N0} − {outbound:N0} = {expected:N0} · 현재 {rack + crane:N0} "
                + $"(랙 {rack:N0} + 크레인 위 {crane:N0}) · 재고에 넣지 않은 입고 진행 화물 {waiting:N0}");
    }

    private static async Task<IntegrityCheck> CheckMessagesAsync(AsrsDbContext db, CancellationToken ct)
    {
        var failed = await db.WmsToWcsMessages.Where(m => m.Status == InterfaceMessageStatus.Error).Select(m => m.TaskNo)
            .Concat(db.WcsToWmsMessages.Where(m => m.Status == InterfaceMessageStatus.Error).Select(m => m.TaskNo)).ToListAsync(ct);
        return Create("처리에 실패한 인터페이스 메시지가 없음", failed, $"실패 {failed.Count:N0}");
    }

    private static IntegrityCheck Create(string name, List<string> problems, string summary) => new(
        name,
        problems.Count == 0,
        problems.Count == 0 ? summary : $"{summary} · 문제: {string.Join(", ", problems.Take(MaxExamples))}"
            + (problems.Count > MaxExamples ? $" 외 {problems.Count - MaxExamples:N0}" : ""));
}
