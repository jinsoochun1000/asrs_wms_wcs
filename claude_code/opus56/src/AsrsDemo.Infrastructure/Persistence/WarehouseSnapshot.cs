using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Settings;
using AsrsDemo.Domain.Warehouse;
using Microsoft.EntityFrameworkCore;

namespace AsrsDemo.Infrastructure.Persistence;

public static class WarehouseSnapshot
{
    /// <summary>
    /// 품목, 셀, 랙에 있는 재고, 설정, 시뮬레이션 시각만 옮긴다. 오더와 작업은 옮기지 않으므로 예약을 풀고 크레인은 입출고대에서 시작한다.
    /// 원본은 읽기만 한다.
    /// </summary>
    /// <param name="target">비어 있는 DB.</param>
    public static async Task CopyStockAsync(AsrsDbContext source, AsrsDbContext target, CancellationToken ct)
    {
        // 읽는 도중 재고가 움직여도 한 시점의 내용이 되도록 한 트랜잭션에서 읽는다. deferred이므로 원본의 쓰기를 막지 않는다.
        await source.Database.OpenConnectionAsync(ct);
        var connection = (Microsoft.Data.Sqlite.SqliteConnection)source.Database.GetDbConnection();
        await using var transaction = connection.BeginTransaction(deferred: true);
        await source.Database.UseTransactionAsync(transaction, ct);

        var now = await source.GetSimulationTimeAsync(ct);
        target.AddRange(await source.Items.AsNoTracking().ToListAsync(ct));
        var cells = await source.Locations.AsNoTracking().ToListAsync(ct);
        foreach (var cell in cells)
        {
            if (cell.Status == LocationStatus.InReserved)
            {
                cell.CancelInbound();
            }
            else if (cell.Status == LocationStatus.OutReserved)
            {
                cell.CancelOutbound();
            }
        }

        target.AddRange(cells);
        var pallets = await source.Pallets.AsNoTracking().Where(p => p.PositionType == PalletPositionType.Rack).ToListAsync(ct);
        target.AddRange(pallets);
        target.AddRange(pallets.Select(p => new StockTransaction(
            StockTransactionType.Initial, p.Lpn, p.ItemCode, p.Qty, null, p.LocationCode, null, now)));
        target.AddRange((await source.Cranes.Select(c => c.CraneNo).ToListAsync(ct)).Select(no => new Crane(no)));
        target.AddRange((await source.SystemSettings.AsNoTracking().ToListAsync(ct)).Select(s =>
            new SystemSetting(s.Key, s.Key == SimulationTimeStore.Key ? SimulationTimeStore.Format(now) : s.Value, s.Description)));
        await target.SaveChangesAsync(ct);
    }
}
