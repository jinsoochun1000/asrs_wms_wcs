using SmartWmsWcs.Domain.Entities;
using SmartWmsWcs.Domain.Enums;
using SmartWmsWcs.Domain.Interfaces;
using SmartWmsWcs.Domain.Models;

namespace SmartWmsWcs.Application.Policies;

/// <summary>
/// FIFO: 입고일시가 가장 오래된 화물 우선
/// </summary>
public sealed class FifoPickingPolicy : IPickingPolicy
{
    public PickingPolicyType PolicyType => PickingPolicyType.Fifo;

    public Inventory? SelectInventory(
        string skuCode,
        IReadOnlyCollection<Inventory> candidates,
        IReadOnlyDictionary<string, Location> locationMap,
        IReadOnlyDictionary<int, CraneStatus> craneMap,
        WarehouseConfig config)
    {
        return candidates
            .OrderBy(i => i.InboundDate)
            .ThenBy(i => i.InventoryId)
            .FirstOrDefault();
    }
}

/// <summary>
/// FEFO: 유통기한이 가장 임박한 화물 우선
/// </summary>
public sealed class FefoPickingPolicy : IPickingPolicy
{
    public PickingPolicyType PolicyType => PickingPolicyType.Fefo;

    public Inventory? SelectInventory(
        string skuCode,
        IReadOnlyCollection<Inventory> candidates,
        IReadOnlyDictionary<string, Location> locationMap,
        IReadOnlyDictionary<int, CraneStatus> craneMap,
        WarehouseConfig config)
    {
        return candidates
            .OrderBy(i => i.ExpiryDate)
            .ThenBy(i => i.InboundDate)
            .FirstOrDefault();
    }
}

/// <summary>
/// Nearest: 현재 크레인 위치 또는 출고 포트와 가장 가까운 화물 우선
/// </summary>
public sealed class NearestPickingPolicy : IPickingPolicy
{
    public PickingPolicyType PolicyType => PickingPolicyType.Nearest;

    public Inventory? SelectInventory(
        string skuCode,
        IReadOnlyCollection<Inventory> candidates,
        IReadOnlyDictionary<string, Location> locationMap,
        IReadOnlyDictionary<int, CraneStatus> craneMap,
        WarehouseConfig config)
    {
        return candidates
            .OrderBy(i =>
            {
                if (!locationMap.TryGetValue(i.LocationId, out var loc))
                    return double.MaxValue;

                if (craneMap.TryGetValue(loc.Aisle, out var crane))
                {
                    double tFromCrane = Kinematics.CalculateTravelTime(crane.CurrentBay, crane.CurrentLevel, loc.Bay, loc.Level, config);
                    double tToPort = Kinematics.CalculateTravelTime(loc.Bay, loc.Level, config.OutboundPortBay, config.OutboundPortLevel, config);
                    return tFromCrane + tToPort;
                }
                return Kinematics.CalculateTravelTime(loc.Bay, loc.Level, config.OutboundPortBay, config.OutboundPortLevel, config);
            })
            .FirstOrDefault();
    }
}
