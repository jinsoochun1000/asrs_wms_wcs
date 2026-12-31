using SmartWmsWcs.Domain.Entities;
using SmartWmsWcs.Domain.Enums;
using SmartWmsWcs.Domain.Interfaces;
using SmartWmsWcs.Domain.Models;

namespace SmartWmsWcs.Application.Policies;

/// <summary>
/// Nearest: I/O 포트 기준 체비쇼프 이동 시간이 가장 짧은 빈 셀
/// </summary>
public sealed class NearestPutawayPolicy : IPutawayPolicy
{
    public PutawayPolicyType PolicyType => PutawayPolicyType.Nearest;

    public Location? SelectLocation(
        ItemMaster item,
        IReadOnlyCollection<Location> availableEmptyLocations,
        IReadOnlyCollection<Location> allLocations,
        WarehouseConfig config)
    {
        return availableEmptyLocations
            .OrderBy(l => Kinematics.CalculateTravelTime(config.InboundPortBay, config.InboundPortLevel, l.Bay, l.Level, config))
            .ThenBy(l => l.Aisle)
            .ThenBy(l => l.Side)
            .FirstOrDefault();
    }
}

/// <summary>
/// ABC Class: A등급은 하단/포트 인근, B등급은 중간, C등급은 상단/후방 배치
/// </summary>
public sealed class AbcClassPutawayPolicy : IPutawayPolicy
{
    public PutawayPolicyType PolicyType => PutawayPolicyType.AbcClass;

    public Location? SelectLocation(
        ItemMaster item,
        IReadOnlyCollection<Location> availableEmptyLocations,
        IReadOnlyCollection<Location> allLocations,
        WarehouseConfig config)
    {
        if (availableEmptyLocations.Count == 0) return null;

        IEnumerable<Location> zone = item.AbcClass switch
        {
            AbcClass.A => availableEmptyLocations.Where(l => l.Bay <= config.BayCount * 0.35 && l.Level <= Math.Ceiling(config.LevelCount * 0.45)),
            AbcClass.B => availableEmptyLocations.Where(l => l.Bay > config.BayCount * 0.25 && l.Bay <= config.BayCount * 0.75),
            _ => availableEmptyLocations.Where(l => l.Bay >= config.BayCount * 0.60 || l.Level >= Math.Ceiling(config.LevelCount * 0.65))
        };

        var candidates = zone.ToList();
        if (candidates.Count == 0)
            candidates = availableEmptyLocations.ToList();

        return item.AbcClass switch
        {
            AbcClass.A => candidates
                .OrderBy(l => Kinematics.CalculateTravelTime(config.InboundPortBay, config.InboundPortLevel, l.Bay, l.Level, config))
                .FirstOrDefault(),
            AbcClass.C => candidates
                .OrderByDescending(l => Kinematics.CalculateTravelTime(config.InboundPortBay, config.InboundPortLevel, l.Bay, l.Level, config))
                .FirstOrDefault(),
            _ => candidates
                .OrderBy(l => Math.Abs(l.Bay - config.BayCount / 2.0) + Math.Abs(l.Level - config.LevelCount / 2.0))
                .FirstOrDefault()
        };
    }
}

/// <summary>
/// Random / Uniform: 특정 동/열 편중을 방지하는 라운드 로빈 + 분산 적재
/// </summary>
public sealed class RandomUniformPutawayPolicy : IPutawayPolicy
{
    private int _aisleCursor;
    private readonly Random _rng = new();
    public PutawayPolicyType PolicyType => PutawayPolicyType.RandomUniform;

    public Location? SelectLocation(
        ItemMaster item,
        IReadOnlyCollection<Location> availableEmptyLocations,
        IReadOnlyCollection<Location> allLocations,
        WarehouseConfig config)
    {
        if (availableEmptyLocations.Count == 0) return null;

        for (int attempt = 0; attempt < config.AisleCount; attempt++)
        {
            int targetAisle = ((_aisleCursor + attempt) % config.AisleCount) + 1;
            var inAisle = availableEmptyLocations.Where(l => l.Aisle == targetAisle).ToList();
            if (inAisle.Count > 0)
            {
                _aisleCursor = targetAisle % config.AisleCount;
                return inAisle[_rng.Next(inAisle.Count)];
            }
        }

        var list = availableEmptyLocations.ToList();
        return list[_rng.Next(list.Count)];
    }
}

/// <summary>
/// Level/Aisle Balancing: 동별 적재율(가동률)이 가장 낮은 동 우선 할당, 동 내부에서는 가장 덜 찬 층 우선
/// </summary>
public sealed class BalancingPutawayPolicy : IPutawayPolicy
{
    public PutawayPolicyType PolicyType => PutawayPolicyType.LevelAisleBalance;

    public Location? SelectLocation(
        ItemMaster item,
        IReadOnlyCollection<Location> availableEmptyLocations,
        IReadOnlyCollection<Location> allLocations,
        WarehouseConfig config)
    {
        if (availableEmptyLocations.Count == 0) return null;

        var aisleRatio = allLocations
            .GroupBy(l => l.Aisle)
            .ToDictionary(
                g => g.Key,
                g => (double)g.Count(l => l.Status is LocationStatus.Occupied or LocationStatus.ReservedIn) / Math.Max(1, g.Count()));

        var levelRatio = allLocations
            .GroupBy(l => (l.Aisle, l.Level))
            .ToDictionary(
                g => g.Key,
                g => (double)g.Count(l => l.Status is LocationStatus.Occupied or LocationStatus.ReservedIn) / Math.Max(1, g.Count()));

        return availableEmptyLocations
            .OrderBy(l => aisleRatio.GetValueOrDefault(l.Aisle, 1.0))
            .ThenBy(l => levelRatio.GetValueOrDefault((l.Aisle, l.Level), 1.0))
            .ThenBy(l => Kinematics.CalculateTravelTime(config.InboundPortBay, config.InboundPortLevel, l.Bay, l.Level, config))
            .FirstOrDefault();
    }
}
