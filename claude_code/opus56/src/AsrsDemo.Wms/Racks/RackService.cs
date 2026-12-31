using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Wms.Stock;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.Wms.Racks;

public sealed class RackService(
    IDbContextFactory<AsrsDbContext> contextFactory, ISimulationClock clock, ILogger<RackService> logger)
{
    public async Task<IReadOnlyList<RackCell>> GetCellsAsync(CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        // 셀 상태와 파렛트를 한 쿼리로 읽어 서로 다른 시점의 데이터가 섞이지 않게 한다.
        var found = await (
            from location in db.Locations.AsNoTracking()
            join pallet in db.Pallets on location.LocationCode equals pallet.LocationCode into pallets
            from pallet in pallets.DefaultIfEmpty()
            join item in db.Items on pallet.ItemCode equals item.ItemCode into items
            from item in items.DefaultIfEmpty()
            orderby location.Aisle, location.Side, location.Bay, location.Level
            select new { Location = location, Pallet = pallet, Item = item }).ToListAsync(ct);
        var now = clock.UtcNow;

        return [.. found.Select(x => new RackCell(
            x.Location.LocationCode, x.Location.Aisle, x.Location.Side, x.Location.Bay, x.Location.Level,
            x.Location.Status, x.Location.IsBlocked, x.Location.BlockReason,
            x.Location.MaxWeight, x.Location.HeightClass, x.Location.Zone,
            x.Pallet is null ? null : new RackPallet(
                x.Pallet.Lpn, x.Item.ItemCode, x.Item.Name, x.Item.AbcClass, x.Pallet.LotNo, x.Pallet.Qty, x.Pallet.Weight,
                x.Pallet.InboundAt!.Value, x.Pallet.ExpireDate, StockAge.GetDays(x.Pallet.InboundAt.Value, now),
                x.Pallet.HoldFlag)))];
    }

    /// <summary>셀을 사용금지로 바꾼다. 이후 할당에서만 제외되고, 이미 예약된 작업은 취소하지 않는다.</summary>
    public Task BlockAsync(string locationCode, string reason, CancellationToken ct = default) =>
        string.IsNullOrWhiteSpace(reason)
            ? throw new BusinessRuleException("사용금지 사유를 입력하세요.")
            : ChangeAsync(locationCode, l => l.Block(reason.Trim()), $"사용금지 ({reason.Trim()})", ct);

    public Task UnblockAsync(string locationCode, CancellationToken ct = default) =>
        ChangeAsync(locationCode, l => l.Unblock(), "사용금지 해제", ct);

    private async Task ChangeAsync(string locationCode, Action<Location> change, string action, CancellationToken ct)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var location = await db.Locations.SingleOrDefaultAsync(l => l.LocationCode == locationCode, ct)
            ?? throw new BusinessRuleException($"셀 {locationCode}을(를) 찾을 수 없습니다.");
        change(location);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException($"다른 작업이 셀 {locationCode}을(를) 먼저 변경했습니다. 새로고침 후 다시 시도하세요.");
        }

        logger.LogInformation("셀 {LocationCode} {Action}", locationCode, action);
    }
}
