using SmartWmsWcs.Domain.Entities;
using SmartWmsWcs.Domain.Enums;

namespace SmartWmsWcs.Domain.Interfaces;

public interface IPutawayPolicy
{
    PutawayPolicyType PolicyType { get; }
    Location? SelectLocation(
        ItemMaster item,
        IReadOnlyCollection<Location> availableEmptyLocations,
        IReadOnlyCollection<Location> allLocations,
        WarehouseConfig config);
}

public interface IPickingPolicy
{
    PickingPolicyType PolicyType { get; }
    Inventory? SelectInventory(
        string skuCode,
        IReadOnlyCollection<Inventory> candidates,
        IReadOnlyDictionary<string, Location> locationMap,
        IReadOnlyDictionary<int, CraneStatus> craneMap,
        WarehouseConfig config);
}

public interface ISchedulingPolicy
{
    SchedulingPolicyType PolicyType { get; }
    WcsTask? SelectNextTask(
        CraneStatus crane,
        IReadOnlyCollection<WcsTask> queuedTasksInAisle,
        WarehouseConfig config,
        WcsTask? justCompletedTask,
        DateTime now);
}
