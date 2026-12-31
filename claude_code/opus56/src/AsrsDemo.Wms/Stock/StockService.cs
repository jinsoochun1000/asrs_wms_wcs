using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Wms.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.Wms.Stock;

public sealed class StockService(
    IDbContextFactory<AsrsDbContext> contextFactory, ISimulationClock clock, ILogger<StockService> logger)
{
    /// <summary>랙에 있는 재고를 입고가 빠른 순으로 찾는다.</summary>
    public async Task<IReadOnlyList<StockRow>> SearchAsync(StockFilter filter, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var now = clock.UtcNow;

        var query =
            from pallet in db.Pallets.AsNoTracking()
            where pallet.PositionType == PalletPositionType.Rack
            join item in db.Items on pallet.ItemCode equals item.ItemCode
            join location in db.Locations on pallet.LocationCode equals location.LocationCode
            select new { Pallet = pallet, Item = item, Location = location };

        if (!string.IsNullOrWhiteSpace(filter.Item))
        {
            var pattern = SearchPattern.Contains(filter.Item);
            query = query.Where(x =>
                EF.Functions.Like(x.Item.ItemCode, pattern, SearchPattern.Escape) ||
                EF.Functions.Like(x.Item.Name, pattern, SearchPattern.Escape));
        }

        if (!string.IsNullOrWhiteSpace(filter.LotNo))
        {
            var pattern = SearchPattern.Contains(filter.LotNo);
            query = query.Where(x => EF.Functions.Like(x.Pallet.LotNo, pattern, SearchPattern.Escape));
        }

        if (!string.IsNullOrWhiteSpace(filter.Lpn))
        {
            var pattern = SearchPattern.Contains(filter.Lpn);
            query = query.Where(x => EF.Functions.Like(x.Pallet.Lpn, pattern, SearchPattern.Escape));
        }

        if (!string.IsNullOrWhiteSpace(filter.LocationCode))
        {
            var pattern = SearchPattern.Contains(filter.LocationCode);
            query = query.Where(x => EF.Functions.Like(x.Location.LocationCode, pattern, SearchPattern.Escape));
        }

        if (filter.HoldOnly)
        {
            query = query.Where(x => x.Pallet.HoldFlag);
        }

        var found = await query.OrderBy(x => x.Pallet.InboundAt).ThenBy(x => x.Pallet.Lpn).ToListAsync(ct);
        return [.. found.Select(x => new StockRow(
            x.Pallet.Lpn, x.Item.ItemCode, x.Item.Name, x.Item.AbcClass, x.Pallet.LotNo, x.Pallet.Qty, x.Pallet.Weight,
            x.Pallet.InboundAt!.Value, x.Pallet.ExpireDate, StockAge.GetDays(x.Pallet.InboundAt.Value, now),
            x.Location.LocationCode, x.Location.Status, x.Location.IsBlocked, x.Pallet.HoldFlag,
            StockAge.IsExpired(x.Pallet.ExpireDate, now)))];
    }

    /// <summary>보류를 설정하거나 해제한다. 하나라도 처리할 수 없으면 아무것도 바꾸지 않는다.</summary>
    public async Task SetHoldAsync(IReadOnlyCollection<string> lpns, bool hold, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var pallets = await db.Pallets
            .Where(p => lpns.Contains(p.Lpn) && p.PositionType == PalletPositionType.Rack)
            .ToListAsync(ct);
        if (pallets.Count != lpns.Distinct().Count())
        {
            throw new BusinessRuleException("선택한 재고 중 이미 랙에서 나간 파렛트가 있습니다. 다시 조회하세요.");
        }

        if (hold)
        {
            var codes = pallets.Select(p => p.LocationCode).ToList();
            var reserved = await db.Locations
                .Where(l => codes.Contains(l.LocationCode) && l.Status == LocationStatus.OutReserved)
                .Select(l => l.LocationCode)
                .ToListAsync(ct);
            if (reserved.Count > 0)
            {
                throw new BusinessRuleException(
                    $"출고예약된 재고는 보류할 수 없습니다. 출고 작업을 먼저 취소하세요: {string.Join(", ", reserved)}");
            }
        }

        pallets.ForEach(p => p.SetHold(hold));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException("다른 작업이 재고를 먼저 변경했습니다. 다시 조회하세요.");
        }

        logger.LogInformation("재고 보류 {Hold}: {Lpns}", hold ? "설정" : "해제", lpns);
    }
}
