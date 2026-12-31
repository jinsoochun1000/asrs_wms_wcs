using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Wms.Stock;
using Microsoft.EntityFrameworkCore;

namespace AsrsDemo.Wms.Demo;

/// <param name="After">시작한 뒤 오더가 들어오는 시점.</param>
/// <param name="LotNo">로트 지정 정책에서만 쓰는 출고 로트. 입고면 null.</param>
public sealed record PlannedOrder(TimeSpan After, OrderType Type, string ItemCode, string? LotNo);

/// <summary>정책마다 똑같이 반복할 수 있도록 미리 정해 둔 오더 목록. 오더 하나는 파렛트 1개다.</summary>
public static class OrderPlan
{
    /// <summary>
    /// 출고는 지금 할당할 수 있는 재고 안에서만 만든다. 어느 정책으로 처리해도 재고가 모자라지 않아 비교 조건이 같아진다.
    /// 출고할 재고가 떨어지면 입고로 대신한다.
    /// </summary>
    public static async Task<IReadOnlyList<PlannedOrder>> CreateAsync(
        AsrsDbContext db, int count, AutoOrderSettings settings, int seed, DateTime nowUtc, CancellationToken ct = default)
    {
        var items = (await db.Items.AsNoTracking().OrderBy(i => i.ItemCode).Select(i => new { i.ItemCode, i.AbcClass }).ToListAsync(ct))
            .ConvertAll(i => (Code: i.ItemCode, Abc: i.AbcClass));
        var stock = (await (
                from pallet in db.Pallets.AsNoTracking()
                where pallet.PositionType == PalletPositionType.Rack && !pallet.HoldFlag
                join cell in db.Locations on pallet.LocationCode equals cell.LocationCode
                where cell.Status == LocationStatus.Occupied && !cell.IsBlocked
                orderby pallet.InboundAt, pallet.Lpn
                select new { pallet.ItemCode, pallet.LotNo, pallet.ExpireDate }).ToListAsync(ct))
            .Where(p => !StockAge.IsExpired(p.ExpireDate, nowUtc))
            .GroupBy(p => p.ItemCode)
            .ToDictionary(g => g.Key, g => new Queue<string>(g.Select(p => p.LotNo)));

        var random = new Random(seed);
        var plan = new List<PlannedOrder>(count);
        var after = TimeSpan.Zero;
        for (var i = 0; i < count; i++)
        {
            after += TimeSpan.FromSeconds(-Math.Log(1 - random.NextDouble()) * 3600 / settings.OrdersPerHour);
            var isInbound = random.NextDouble() < settings.InboundRatio;
            if (!isInbound
                && DemoOrderSource.ChooseItem(items.Where(x => stock.TryGetValue(x.Code, out var lots) && lots.Count > 0), settings.Abc, random) is { } outbound)
            {
                plan.Add(new PlannedOrder(after, OrderType.Outbound, outbound, stock[outbound].Dequeue()));
            }
            else if (DemoOrderSource.ChooseItem(items, settings.Abc, random) is { } inbound)
            {
                plan.Add(new PlannedOrder(after, OrderType.Inbound, inbound, null));
            }
        }

        return plan;
    }
}
