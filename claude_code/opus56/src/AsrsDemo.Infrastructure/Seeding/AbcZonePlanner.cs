using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Items;
using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Infrastructure.Seeding;

/// <summary>모든 셀을 만들고 동마다 입출고대에서 가까운 순으로 A 20%, B 30%, C 50% 구역을 매긴다(6.1).</summary>
public static class AbcZonePlanner
{
    private const double ZoneARatio = 0.2;
    private const double ZoneABRatio = 0.5;

    public static IReadOnlyList<Location> CreateLocations(WarehouseLayout layout, TravelTimeCalculator travelTime)
    {
        var cellsInAisle = (
            from side in Enum.GetValues<RackSide>().Take(layout.Sides)
            from bay in Enumerable.Range(1, layout.Bays)
            from level in Enumerable.Range(1, layout.Levels)
            from depth in Enumerable.Range(1, layout.Depths)
            orderby travelTime.GetTravelSeconds(CranePosition.Station, new CranePosition(bay, level)), bay, level, side, depth
            select (side, bay, level, depth)).ToList();

        var zoneAEnd = (int)Math.Round(cellsInAisle.Count * ZoneARatio);
        var zoneBEnd = (int)Math.Round(cellsInAisle.Count * ZoneABRatio);

        return [..
            from aisle in Enumerable.Range(1, layout.Aisles)
            from ranked in cellsInAisle.Index()
            let cell = ranked.Item
            let zone = ranked.Index < zoneAEnd ? AbcClass.A : ranked.Index < zoneBEnd ? AbcClass.B : AbcClass.C
            select new Location(
                aisle, cell.side, cell.bay, cell.level, cell.depth,
                layout.CellMaxWeightKg, layout.GetHeightClass(cell.level), zone)];
    }
}
