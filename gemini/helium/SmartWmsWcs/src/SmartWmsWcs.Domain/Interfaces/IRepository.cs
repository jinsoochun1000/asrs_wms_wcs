using SmartWmsWcs.Domain.Entities;
using SmartWmsWcs.Domain.Enums;

namespace SmartWmsWcs.Domain.Interfaces;

public interface ILogWriter
{
    void Write(EventLogLevel level, string source, string message, int? aisle = null);
    Task<List<EventLog>> GetRecentAsync(int count = 200);
}

public interface IWmsRepository
{
    Task<List<ItemMaster>> GetItemsAsync();
    Task UpsertItemAsync(ItemMaster item);

    Task<List<Location>> GetLocationsAsync();
    Task UpdateLocationAsync(Location location);

    Task<List<Inventory>> GetInventoriesAsync();
    Task AddInventoryAsync(Inventory inventory);
    Task UpdateInventoryAsync(Inventory inventory);
    Task DeleteInventoryAsync(long inventoryId);

    Task<List<WmsOrder>> GetOrdersAsync(int maxCount = 500);
    Task AddOrderAsync(WmsOrder order);
    Task UpdateOrderAsync(WmsOrder order);

    Task<List<WcsTask>> GetTasksAsync(int maxCount = 500);
    Task<List<WcsTask>> GetUnfinishedTasksAsync();
    Task AddTaskAsync(WcsTask task);
    Task UpdateTaskAsync(WcsTask task);

    Task<List<CraneStatus>> GetCraneStatusesAsync();
    Task UpdateCraneStatusAsync(CraneStatus status);
    Task SaveCraneStatusesAsync(IEnumerable<CraneStatus> statuses);

    Task<List<EventLog>> GetEventLogsAsync(int count = 200);
    Task AddEventLogAsync(EventLog log);
}
