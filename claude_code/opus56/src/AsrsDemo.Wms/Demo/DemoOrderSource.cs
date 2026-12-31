using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Items;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Infrastructure.Settings;
using AsrsDemo.Wms.Orders;
using AsrsDemo.Wms.Stock;
using Microsoft.EntityFrameworkCore;

namespace AsrsDemo.Wms.Demo;

/// <summary>품목 등급별 오더 비율. 합이 1이나 100일 필요는 없다.</summary>
public sealed record AbcRatio(double A, double B, double C)
{
    public static AbcRatio Default { get; } = new(60, 30, 10);

    public double Of(AbcClass abc) => abc switch
    {
        AbcClass.A => A,
        AbcClass.B => B,
        AbcClass.C => C,
        _ => throw new ArgumentOutOfRangeException(nameof(abc), abc, null),
    };
}

/// <summary>자동 오더와 시나리오에 쓸 품목을 고른다. 출고는 지금 할당할 수 있는 재고가 있는 품목만 고른다.</summary>
public sealed class DemoOrderSource(IDbContextFactory<AsrsDbContext> contextFactory, ISimulationClock clock)
{
    /// <returns>파렛트 1개짜리 오더 행. 고를 품목이 없으면 null.</returns>
    public async Task<OrderLineInput?> PickAsync(OrderType type, AbcRatio ratio, Random random, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var items = await db.Items.AsNoTracking().OrderBy(i => i.ItemCode)
            .Select(i => new { i.ItemCode, i.AbcClass }).ToListAsync(ct);
        var lots = new Dictionary<string, string>();
        if (type == OrderType.Outbound)
        {
            var now = clock.UtcNow;
            var stocks = await (
                from pallet in db.Pallets.AsNoTracking()
                where pallet.PositionType == PalletPositionType.Rack && !pallet.HoldFlag
                join cell in db.Locations on pallet.LocationCode equals cell.LocationCode
                where cell.Status == LocationStatus.Occupied && !cell.IsBlocked
                orderby pallet.InboundAt, pallet.Lpn
                select new { pallet.ItemCode, pallet.LotNo, pallet.ExpireDate }).ToListAsync(ct);
            foreach (var stock in stocks.Where(s => !StockAge.IsExpired(s.ExpireDate, now)))
            {
                lots.TryAdd(stock.ItemCode, stock.LotNo);
            }

            items.RemoveAll(i => !lots.ContainsKey(i.ItemCode));
        }

        if (ChooseItem(items.Select(i => (i.ItemCode, i.AbcClass)), ratio, random) is not { } code)
        {
            return null;
        }

        // 로트 지정 정책에서는 로트가 없으면 출고할 수 없다.
        var policy = await db.LoadSettingsAsync<PolicySettings>(SettingRows.PolicySection, ct);
        return new OrderLineInput(
            code, type == OrderType.Outbound && policy.Retrieval == RetrievalPolicyType.LotSpecified ? lots[code] : null, 1);
    }

    /// <summary>등급 비율에 따라 등급을 뽑고 그 안에서 품목을 고르게 뽑는다.</summary>
    /// <returns>비율이 0보다 큰 등급의 품목이 없으면 null.</returns>
    internal static string? ChooseItem(IEnumerable<(string Code, AbcClass Abc)> items, AbcRatio ratio, Random random)
    {
        var classes = items.GroupBy(i => i.Abc).Where(g => ratio.Of(g.Key) > 0).OrderBy(g => g.Key).ToList();
        if (classes.Count == 0)
        {
            return null;
        }

        var target = random.NextDouble() * classes.Sum(g => ratio.Of(g.Key));
        var chosen = classes.Find(g => (target -= ratio.Of(g.Key)) < 0) ?? classes[^1];
        return chosen.ElementAt(random.Next(chosen.Count())).Code;
    }
}
