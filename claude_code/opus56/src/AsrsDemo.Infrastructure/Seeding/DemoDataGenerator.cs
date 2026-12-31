using System.Globalization;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Items;
using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Infrastructure.Seeding;

public sealed record DemoData(
    IReadOnlyList<Item> Items,
    IReadOnlyList<Location> Locations,
    IReadOnlyList<Pallet> Pallets,
    IReadOnlyList<Crane> Cranes,
    IReadOnlyList<StockTransaction> Transactions);

/// <summary>같은 설정이면 항상 같은 초기 데이터를 만든다. DB에는 접근하지 않는다.</summary>
public static class DemoDataGenerator
{
    private const int MaxStockAgeDays = 90;

    // 시작 시점에 이미 만료된 재고가 생기지 않도록 남겨 두는 최소 유통기한
    private const int MinRemainingShelfLifeDays = 5;
    private const int PalletsPerLot = 4;
    private const double SameZoneProbability = 0.7;

    // 등급별 재고 비중. 품목 수가 적은 A가 품목당 재고는 가장 많다.
    private static readonly Dictionary<AbcClass, double> StockShare = new()
    {
        [AbcClass.A] = 0.40,
        [AbcClass.B] = 0.35,
        [AbcClass.C] = 0.25,
    };

    public static DemoData Generate(WarehouseLayout layout, CraneSpec craneSpec, DemoDataOptions options)
    {
        var random = new Random(options.RandomSeed);
        var baseTime = options.BaseTime.UtcDateTime;
        var items = DemoItems.Create();
        var locations = AbcZonePlanner.CreateLocations(layout, new TravelTimeCalculator(craneSpec, layout));
        var palletCount = (int)Math.Round(layout.TotalCells * options.FillRate);

        var placements = PlaceItems(items, locations, palletCount, craneSpec.MaxLoadKg, random);
        var pallets = CreatePallets(placements, baseTime, random);

        return new DemoData(
            items,
            locations,
            pallets,
            [.. Enumerable.Range(1, layout.Aisles).Select(no => new Crane(no))],
            [.. pallets.Select(p => new StockTransaction(
                StockTransactionType.Initial, p.Lpn, p.ItemCode, p.Qty, null, p.LocationCode, null, baseTime))]);
    }

    private static List<(Item Item, Location Cell)> PlaceItems(
        IReadOnlyList<Item> items, IReadOnlyList<Location> locations, int count, double craneMaxLoad, Random random)
    {
        var emptyByAisle = locations.GroupBy(l => l.Aisle).OrderBy(g => g.Key).Select(g => g.ToList()).ToList();
        var placements = new List<(Item, Location)>(count);

        while (placements.Count < count)
        {
            var placeable = items
                .Where(i => i.PalletWeight <= craneMaxLoad && emptyByAisle.Any(cells => cells.Any(c => CanStore(c, i))))
                .ToList();
            if (placeable.Count == 0)
            {
                throw new InvalidOperationException(
                    $"초기 재고 {count}개 중 {placements.Count}개만 배치할 수 있습니다. 셀 허용 중량, High 층 수, 적재율 설정을 확인하세요.");
            }

            // 처음에는 모든 품목을 하나씩 넣고, 그다음부터 등급별 비중으로 고른다.
            var item = placements.Count < items.Count && placeable.Contains(items[placements.Count])
                ? items[placements.Count]
                : PickWeighted(placeable, random);

            // 가장 비어 있는 동부터 채워 동별 적재량을 맞춘다(OrderBy는 안정 정렬이라 동점이면 앞 동).
            var cells = emptyByAisle.OrderByDescending(c => c.Count).First(c => c.Any(cell => CanStore(cell, item)));
            var candidates = cells.Where(c => CanStore(c, item)).ToList();
            var sameZone = candidates.Where(c => c.Zone == item.AbcClass).ToList();
            var pool = sameZone.Count > 0 && random.NextDouble() < SameZoneProbability ? sameZone : candidates;

            var cell = pool[random.Next(pool.Count)];
            cells.Remove(cell);
            placements.Add((item, cell));
        }

        return placements;
    }

    private static bool CanStore(Location cell, Item item) => cell.Fits(item.PalletWeight, item.HeightClass);

    private static Item PickWeighted(List<Item> items, Random random)
    {
        var countByClass = items.CountBy(i => i.AbcClass).ToDictionary();
        double WeightOf(Item item) => StockShare[item.AbcClass] / countByClass[item.AbcClass];

        var target = random.NextDouble() * items.Sum(WeightOf);
        foreach (var item in items)
        {
            target -= WeightOf(item);
            if (target < 0)
            {
                return item;
            }
        }

        return items[^1];
    }

    private static List<Pallet> CreatePallets(List<(Item Item, Location Cell)> placements, DateTime baseTime, Random random)
    {
        var stocks = new List<(Item Item, Location Cell, DateTime LotDate, DateTime InboundAt)>(placements.Count);
        foreach (var group in placements.GroupBy(p => p.Item))
        {
            var maxAge = Math.Min(MaxStockAgeDays, (group.Key.ShelfLifeDays ?? int.MaxValue) - MinRemainingShelfLifeDays);
            foreach (var lot in group.Chunk(PalletsPerLot))
            {
                var lotDate = baseTime.Date.AddDays(-random.Next(1, Math.Max(2, maxAge + 1)));
                stocks.AddRange(lot.Select(p => (p.Item, p.Cell, lotDate, lotDate.AddMinutes(random.Next(24 * 60)))));
            }
        }

        // 먼저 들어온 파렛트가 앞 번호를 갖도록 입고 순으로 LPN을 매긴다.
        return [.. stocks
            .OrderBy(s => s.InboundAt).ThenBy(s => s.Cell.LocationCode, StringComparer.Ordinal)
            .Select((s, index) => StorePallet($"P{index + 1:00000000}", s.Item, s.Cell, s.LotDate, s.InboundAt))];
    }

    private static Pallet StorePallet(string lpn, Item item, Location cell, DateTime lotDate, DateTime inboundAt)
    {
        var lotNo = $"L{lotDate.ToString("yyMMdd", CultureInfo.InvariantCulture)}-{item.ItemCode[^3..]}";
        DateTime? expireDate = item.ShelfLifeDays is { } days ? lotDate.AddDays(days) : null;
        var pallet = new Pallet(lpn, item.ItemCode, lotNo, item.QtyPerPallet, item.PalletWeight, expireDate);

        cell.ReserveInbound();
        pallet.ArriveAtInboundStation();
        pallet.MoveOntoCrane();
        pallet.StoreInRack(cell.LocationCode, inboundAt);
        cell.CompleteInbound();
        return pallet;
    }
}
