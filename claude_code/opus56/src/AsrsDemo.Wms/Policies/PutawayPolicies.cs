using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Items;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Wms.Policies;

/// <summary>입고할 파렛트의 조건.</summary>
public sealed record PutawayRequest(string ItemCode, AbcClass AbcClass, double Weight, HeightClass HeightClass);

/// <summary>동 하나의 현재 부하. 한 오더 안에서도 파렛트를 할당할 때마다 갱신한다.</summary>
public sealed class AisleLoad
{
    public int TotalCells { get; init; }

    /// <summary>비어 있지 않은(예약 포함) 셀 수.</summary>
    public int UsedCells { get; set; }

    /// <summary>바로 쓸 수 있는 공셀 수. 사용금지 셀은 세지 않는다.</summary>
    public int EmptyCells { get; set; }

    /// <summary>아직 끝나지 않은 작업 수.</summary>
    public int PendingTasks { get; set; }

    /// <summary>품목별 파렛트 수. 입고 중인 파렛트도 포함한다.</summary>
    public Dictionary<string, int> PalletsByItem { get; init; } = [];

    public double FillRate => TotalCells == 0 ? 0 : (double)UsedCells / TotalCells;
}

/// <summary>정책이 판단에 쓰는 창고 상태.</summary>
public sealed class PolicyContext(
    PolicySettings settings, TravelTimeCalculator travelTime, WarehouseLayout layout, IReadOnlyDictionary<int, AisleLoad> aisles)
{
    /// <summary>입출고대에서 가장 먼 셀까지의 이동시간.</summary>
    private readonly double _maxTravelSeconds =
        travelTime.GetTravelSeconds(CranePosition.Station, new CranePosition(layout.Bays, layout.Levels));

    public PolicySettings Settings => settings;

    public AisleLoad GetLoad(int aisle) => aisles[aisle];

    public int TotalPendingTasks => aisles.Values.Sum(a => a.PendingTasks);

    public int GetTotalPallets(string itemCode) => aisles.Values.Sum(a => a.PalletsByItem.GetValueOrDefault(itemCode));

    /// <summary>입고대·출고대와 셀 사이의 이동시간(초).</summary>
    public double GetTravelSeconds(Location cell) =>
        travelTime.GetTravelSeconds(CranePosition.Station, new CranePosition(cell.Bay, cell.Level));

    public double GetTravelRatio(Location cell) => GetTravelSeconds(cell) / _maxTravelSeconds;

    /// <summary>1층은 0, 맨 위층은 1.</summary>
    public double GetLevelRatio(Location cell) => layout.Levels <= 1 ? 0 : (cell.Level - 1.0) / (layout.Levels - 1);
}

/// <summary>입고 로케이션 할당 정책(6.1).</summary>
public interface IPutawayPolicy
{
    PutawayPolicyType Type { get; }

    /// <param name="candidates">공통 필터를 통과한 셀.</param>
    /// <returns>고른 셀. 후보가 없으면 null.</returns>
    Location? Select(IEnumerable<Location> candidates, PutawayRequest request, PolicyContext context);
}

internal static class CellOrdering
{
    // 계산 순서에 따른 미세한 오차로 동점이 깨지지 않게 한다.
    private const int ScoreDigits = 9;

    public static double Rounded(double score) => Math.Round(score, ScoreDigits);

    /// <summary>동점이면 동 → 칸 → 층 순. 면과 깊이는 그다음이다.</summary>
    public static IOrderedEnumerable<Location> ThenByAddress(this IOrderedEnumerable<Location> cells) =>
        cells.ThenBy(c => c.Aisle).ThenBy(c => c.Bay).ThenBy(c => c.Level).ThenBy(c => c.Side).ThenBy(c => c.Depth);
}

public sealed class NearestPutawayPolicy : IPutawayPolicy
{
    public PutawayPolicyType Type => PutawayPolicyType.Nearest;

    public Location? Select(IEnumerable<Location> candidates, PutawayRequest request, PolicyContext context) =>
        candidates.OrderBy(c => CellOrdering.Rounded(context.GetTravelSeconds(c))).ThenByAddress().FirstOrDefault();
}

public sealed class AisleBalancePutawayPolicy : IPutawayPolicy
{
    public PutawayPolicyType Type => PutawayPolicyType.AisleBalance;

    public Location? Select(IEnumerable<Location> candidates, PutawayRequest request, PolicyContext context) =>
        candidates
            .OrderBy(c => context.GetLoad(c.Aisle).PendingTasks)
            .ThenBy(c => context.GetLoad(c.Aisle).FillRate)
            // 여기까지 같으면 한 동으로 좁힌 다음 그 안에서 가장 가까운 셀을 고른다.
            .ThenBy(c => c.Aisle)
            .ThenBy(c => CellOrdering.Rounded(context.GetTravelSeconds(c)))
            .ThenByAddress()
            .FirstOrDefault();
}

public sealed class AbcZonePutawayPolicy : IPutawayPolicy
{
    public PutawayPolicyType Type => PutawayPolicyType.AbcZone;

    public Location? Select(IEnumerable<Location> candidates, PutawayRequest request, PolicyContext context) =>
        candidates
            .OrderBy(c => Math.Abs(c.Zone - request.AbcClass))
            .ThenBy(c => CellOrdering.Rounded(context.GetTravelSeconds(c)))
            .ThenByAddress()
            .FirstOrDefault();
}

public sealed class WeightedPutawayPolicy : IPutawayPolicy
{
    private const double MaxZoneGap = AbcClass.C - AbcClass.A;

    public PutawayPolicyType Type => PutawayPolicyType.Weighted;

    public Location? Select(IEnumerable<Location> candidates, PutawayRequest request, PolicyContext context) =>
        candidates.OrderBy(c => GetScore(c, request, context)).ThenByAddress().FirstOrDefault();

    /// <summary>낮을수록 좋다. 모든 항목은 0~1이다.</summary>
    public static double GetScore(Location cell, PutawayRequest request, PolicyContext context)
    {
        var weights = context.Settings;
        var load = context.GetLoad(cell.Aisle);
        return CellOrdering.Rounded(
            (weights.TravelTimeWeight * context.GetTravelRatio(cell))
            + (weights.PendingTaskWeight * GetRatio(load.PendingTasks, context.TotalPendingTasks))
            + (weights.FillRateWeight * load.FillRate)
            + (weights.ZoneMismatchWeight * Math.Abs(cell.Zone - request.AbcClass) / MaxZoneGap)
            + (weights.ItemConcentrationWeight
                * GetRatio(load.PalletsByItem.GetValueOrDefault(request.ItemCode), context.GetTotalPallets(request.ItemCode)))
            + (weights.HeavyHighWeight * (request.Weight / cell.MaxWeight) * context.GetLevelRatio(cell)));
    }

    private static double GetRatio(int part, int total) => total == 0 ? 0 : (double)part / total;
}
