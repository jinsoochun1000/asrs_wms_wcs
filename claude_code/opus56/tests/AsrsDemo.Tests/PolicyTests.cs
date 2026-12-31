using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Items;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Wms.Policies;

namespace AsrsDemo.Tests;

/// <summary>고정된 데이터로 정책마다 어떤 셀과 재고를 고르는지 확인한다.</summary>
public class PolicyTests
{
    private static readonly DateTime Day0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly PutawayRequest LightA = new("ITEM", AbcClass.A, 100, HeightClass.Low);

    [Fact]
    public void Nearest_picks_the_shortest_travel_and_breaks_ties_by_address()
    {
        Location[] cells = [Cell(2, 1, 1), Cell(1, 9, 1), Cell(1, 1, 1)];

        Assert.Equal("01-L-01-01-1", Select(new NearestPutawayPolicy(), cells, LightA, Context()));
    }

    [Fact]
    public void Tie_break_order_is_aisle_then_bay_then_level()
    {
        // 승강이 더 오래 걸려 1칸과 2칸의 이동시간이 같다.
        Location[] cells = [Cell(1, 2, 5), Cell(2, 1, 5), Cell(1, 1, 5)];

        Assert.Equal("01-L-01-05-1", Select(new NearestPutawayPolicy(), cells, LightA, Context()));
    }

    [Fact]
    public void Aisle_balance_prefers_fewer_tasks_then_lower_fill()
    {
        Location[] cells = [Cell(1, 1, 1), Cell(2, 5, 1), Cell(2, 9, 1), Cell(3, 1, 1)];
        var policy = new AisleBalancePutawayPolicy();

        Assert.Equal("02-L-05-01-1", Select(policy, cells, LightA, Context(Load(tasks: 3, used: 0), Load(tasks: 1, used: 150), Load(tasks: 2, used: 0))));
        Assert.Equal("03-L-01-01-1", Select(policy, cells, LightA, Context(Load(used: 90), Load(used: 80), Load(used: 70))));
    }

    [Fact]
    public void Abc_zone_uses_the_same_zone_then_the_adjacent_one()
    {
        var policy = new AbcZonePutawayPolicy();
        Location[] cells = [Cell(1, 1, 1, AbcClass.A), Cell(1, 8, 1, AbcClass.B), Cell(1, 15, 1, AbcClass.C)];

        Assert.Equal("01-L-15-01-1", Select(policy, cells, LightA with { AbcClass = AbcClass.C }, Context()));
        Assert.Equal("01-L-08-01-1", Select(policy, cells[..2], LightA with { AbcClass = AbcClass.C }, Context()));
        // B는 A와 C가 똑같이 인접하므로 가까운 쪽을 고른다.
        Assert.Equal("01-L-01-01-1", Select(policy, [cells[2], cells[0]], LightA with { AbcClass = AbcClass.B }, Context()));
    }

    [Fact]
    public void Weighted_score_matches_the_formula()
    {
        // 가장 먼 셀의 맨 위층, 구역 불일치 최대, 허용 중량의 절반
        var cell = Cell(1, 20, 10, AbcClass.C);
        var context = Context(
            Load(tasks: 1, used: 100, ("ITEM", 1)), Load(tasks: 3, used: 0, ("ITEM", 3)), Load());

        var score = WeightedPutawayPolicy.GetScore(cell, LightA with { Weight = 500 }, context);

        Assert.Equal((0.30 * 1) + (0.20 * 0.25) + (0.10 * 0.5) + (0.20 * 1) + (0.10 * 0.25) + (0.10 * 0.5), score, 9);
    }

    [Fact]
    public void Weighted_spreads_one_item_over_aisles_and_keeps_heavy_pallets_low()
    {
        var policy = new WeightedPutawayPolicy();
        Assert.Equal(
            "02-L-01-01-1",
            Select(policy, [Cell(1, 1, 1), Cell(2, 1, 1)], LightA, Context(Load(items: ("ITEM", 2)), Load(items: ("ITEM", 1)), Load())));

        // 이동시간이 같은 두 셀 중 무거운 화물은 낮은 층으로 간다.
        Location high = Cell(1, 20, 5), low = Cell(1, 20, 1);
        Assert.Equal(low.LocationCode, Select(policy, [high, low], LightA with { Weight = 1000 }, Context()));
    }

    [Fact]
    public void Changing_a_weight_changes_the_choice()
    {
        Location[] cells = [Cell(1, 1, 1, AbcClass.C), Cell(1, 20, 1, AbcClass.A)];
        var onlyTravel = new PolicySettings
        {
            TravelTimeWeight = 1, PendingTaskWeight = 0, FillRateWeight = 0, ZoneMismatchWeight = 0, ItemConcentrationWeight = 0, HeavyHighWeight = 0,
        };
        var onlyZone = new PolicySettings
        {
            TravelTimeWeight = 0, PendingTaskWeight = 0, FillRateWeight = 0, ZoneMismatchWeight = 1, ItemConcentrationWeight = 0, HeavyHighWeight = 0,
        };

        Assert.Equal("01-L-01-01-1", Select(new WeightedPutawayPolicy(), cells, LightA, Context(onlyTravel)));
        Assert.Equal("01-L-20-01-1", Select(new WeightedPutawayPolicy(), cells, LightA, Context(onlyZone)));
    }

    [Fact]
    public void No_candidate_means_no_cell()
    {
        IPutawayPolicy[] policies =
            [new NearestPutawayPolicy(), new AisleBalancePutawayPolicy(), new AbcZonePutawayPolicy(), new WeightedPutawayPolicy()];

        Assert.All(policies, p => Assert.Null(p.Select([], LightA, Context())));
    }

    [Theory]
    [InlineData(RetrievalPolicyType.Fifo, "OLD,MID,NEW")]
    [InlineData(RetrievalPolicyType.Lifo, "NEW,MID,OLD")]
    // 유통기한: MID 2/1, NEW 3/1, OLD 없음
    [InlineData(RetrievalPolicyType.Fefo, "MID,NEW,OLD")]
    // 칸: NEW 1, OLD 5, MID 15
    [InlineData(RetrievalPolicyType.Nearest, "NEW,OLD,MID")]
    [InlineData(RetrievalPolicyType.LotSpecified, "OLD,MID,NEW")]
    public void Retrieval_policies_order_the_same_stock_differently(RetrievalPolicyType type, string expected)
    {
        List<RetrievalCandidate> candidates =
        [
            Stock("MID", Cell(1, 15, 1), Day0.AddDays(2), new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc)),
            Stock("NEW", Cell(1, 1, 1), Day0.AddDays(3), new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc)),
            Stock("OLD", Cell(1, 5, 1), Day0.AddDays(1), null),
        ];
        var policy = Retrieval(type);

        var picked = new List<string>();
        while (policy.Select(candidates, Context()) is { } next)
        {
            candidates.Remove(next);
            picked.Add(next.Pallet.Lpn);
        }

        Assert.Equal(expected, string.Join(",", picked));
    }

    [Theory]
    [InlineData(RetrievalPolicyType.Fifo)]
    [InlineData(RetrievalPolicyType.Fefo)]
    [InlineData(RetrievalPolicyType.Lifo)]
    [InlineData(RetrievalPolicyType.Nearest)]
    [InlineData(RetrievalPolicyType.LotSpecified)]
    public void Equal_primary_keys_prefer_the_aisle_with_fewer_tasks(RetrievalPolicyType type)
    {
        RetrievalCandidate[] candidates =
            [Stock("P1", Cell(1, 3, 1), Day0, Day0.AddDays(30)), Stock("P2", Cell(2, 3, 1), Day0, Day0.AddDays(30))];

        Assert.Equal("P2", Retrieval(type).Select(candidates, Context(Load(tasks: 2), Load(tasks: 1), Load()))!.Pallet.Lpn);
    }

    [Fact]
    public void Default_weights_match_the_specification()
    {
        var policy = new PolicySettings();

        Assert.Equal((PutawayPolicyType.Weighted, RetrievalPolicyType.Fifo, 2), (policy.Putaway, policy.Retrieval, policy.MinEmptyCellsPerAisle));
        Assert.Equal(
            [0.30, 0.20, 0.10, 0.20, 0.10, 0.10],
            new[]
            {
                policy.TravelTimeWeight, policy.PendingTaskWeight, policy.FillRateWeight,
                policy.ZoneMismatchWeight, policy.ItemConcentrationWeight, policy.HeavyHighWeight,
            });
        Assert.Empty(policy.Validate());
        Assert.NotEmpty(new PolicySettings { FillRateWeight = -0.1 }.Validate());
        Assert.NotEmpty(new PolicySettings { MinEmptyCellsPerAisle = -1 }.Validate());
    }

    private static IRetrievalPolicy Retrieval(RetrievalPolicyType type)
    {
        IRetrievalPolicy[] all =
        [
            new FifoRetrievalPolicy(), new FefoRetrievalPolicy(), new LifoRetrievalPolicy(),
            new NearestRetrievalPolicy(), new LotSpecifiedRetrievalPolicy(),
        ];
        return all.Single(p => p.Type == type);
    }

    private static string? Select(IPutawayPolicy policy, Location[] cells, PutawayRequest request, PolicyContext context) =>
        policy.Select(cells, request, context)?.LocationCode;

    private static Location Cell(int aisle, int bay, int level, AbcClass zone = AbcClass.A) =>
        new(aisle, RackSide.Left, bay, level, 1, 1000, HeightClass.High, zone);

    private static RetrievalCandidate Stock(string lpn, Location cell, DateTime inboundAt, DateTime? expireDate)
    {
        var pallet = new Pallet(lpn, "ITEM", "LOT", 1, 1, expireDate);
        pallet.ArriveAtInboundStation();
        pallet.MoveOntoCrane();
        pallet.StoreInRack(cell.LocationCode, inboundAt);
        return new RetrievalCandidate(pallet, cell);
    }

    private static AisleLoad Load(int tasks = 0, int used = 0, params (string Item, int Count)[] items) => new()
    {
        TotalCells = 200, UsedCells = used, EmptyCells = 200 - used, PendingTasks = tasks,
        PalletsByItem = items.ToDictionary(i => i.Item, i => i.Count),
    };

    private static PolicyContext Context(params AisleLoad[] loads) => Context(new PolicySettings(), loads);

    private static PolicyContext Context(PolicySettings settings, params AisleLoad[] loads)
    {
        var layout = new WarehouseLayout();
        if (loads.Length == 0)
        {
            loads = [Load(), Load(), Load()];
        }

        return new PolicyContext(
            settings, new TravelTimeCalculator(new CraneSpec(), layout), layout, loads.Index().ToDictionary(x => x.Index + 1, x => x.Item));
    }
}
