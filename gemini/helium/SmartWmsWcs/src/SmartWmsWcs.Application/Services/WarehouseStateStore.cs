using SmartWmsWcs.Application.Models;
using SmartWmsWcs.Domain.Entities;
using SmartWmsWcs.Domain.Enums;
using SmartWmsWcs.Domain.Interfaces;

namespace SmartWmsWcs.Application.Services;

/// <summary>
/// 인메모리 운영 상태 저장소 (SQLite WAL과 동기화).
/// 시뮬레이션 틱과 2D 캔버스 렌더링이 DB I/O 병목 없이 동작하도록 한다.
/// </summary>
public class WarehouseStateStore
{
    private readonly IWmsRepository _repository;
    public object SyncRoot { get; } = new();

    public Dictionary<string, ItemMaster> Items { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, Location> Locations { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<long, Inventory> Inventories { get; } = new();
    public Dictionary<string, WmsOrder> Orders { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, WcsTask> Tasks { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<int, CraneStatus> Cranes { get; } = new();
    public AlgorithmComparisonStats Comparison { get; } = new();
    public double SimulationElapsedSeconds { get; set; }

    public WarehouseStateStore(IWmsRepository repository)
    {
        _repository = repository;
    }

    public async Task LoadFromDatabaseAsync()
    {
        var items = await _repository.GetItemsAsync();
        var locations = await _repository.GetLocationsAsync();
        var inventories = await _repository.GetInventoriesAsync();
        var orders = await _repository.GetOrdersAsync(1000);
        var tasks = await _repository.GetTasksAsync(1000);
        var cranes = await _repository.GetCraneStatusesAsync();

        lock (SyncRoot)
        {
            Items.Clear();
            foreach (var item in items) Items[item.SkuCode] = item;

            Locations.Clear();
            foreach (var loc in locations) Locations[loc.LocationId] = loc;

            Inventories.Clear();
            foreach (var inv in inventories) Inventories[inv.InventoryId] = inv;

            Orders.Clear();
            foreach (var ord in orders) Orders[ord.OrderId] = ord;

            Tasks.Clear();
            foreach (var t in tasks) Tasks[t.TaskId] = t;

            Cranes.Clear();
            foreach (var c in cranes) Cranes[c.Aisle] = c;

            RebuildComparisonMetrics();
        }
    }

    private void RebuildComparisonMetrics()
    {
        Comparison.SingleCommand.CompletedCount = 0;
        Comparison.SingleCommand.TotalExecutionSeconds = 0;
        Comparison.SingleCommand.TotalTravelDistanceM = 0;
        Comparison.SingleCommand.EmptyTravelDistanceM = 0;
        Comparison.SingleCommand.DualCommandChainedCount = 0;

        Comparison.DualCommand.CompletedCount = 0;
        Comparison.DualCommand.TotalExecutionSeconds = 0;
        Comparison.DualCommand.TotalTravelDistanceM = 0;
        Comparison.DualCommand.EmptyTravelDistanceM = 0;
        Comparison.DualCommand.DualCommandChainedCount = 0;

        Comparison.Aging.CompletedCount = 0;
        Comparison.Aging.TotalExecutionSeconds = 0;
        Comparison.Aging.TotalTravelDistanceM = 0;
        Comparison.Aging.EmptyTravelDistanceM = 0;
        Comparison.Aging.DualCommandChainedCount = 0;

        foreach (var task in Tasks.Values.Where(t => t.Status == WcsTaskStatus.Completed))
        {
            RecordTaskCompletionMetrics(task);
        }

        double maxCraneElapsed = Cranes.Values.Count > 0 ? Cranes.Values.Max(c => c.TotalElapsedSeconds) : 0;
        if (maxCraneElapsed > SimulationElapsedSeconds)
            SimulationElapsedSeconds = maxCraneElapsed;
    }

    public void RecordTaskCompletionMetrics(WcsTask task)
    {
        var bucket = task.SchedulingPolicy switch
        {
            SchedulingPolicyType.SingleCommand => Comparison.SingleCommand,
            SchedulingPolicyType.DualCommand => Comparison.DualCommand,
            _ => Comparison.Aging
        };

        bucket.CompletedCount++;
        bucket.TotalExecutionSeconds += task.ExecutionSeconds;
        bucket.TotalTravelDistanceM += task.TotalTravelDistanceM;
        bucket.EmptyTravelDistanceM += task.EmptyTravelDistanceM;
        if (task.IsDualCommandPair)
            bucket.DualCommandChainedCount++;
    }

    public void PersistFireAndForget(Func<IWmsRepository, Task> action)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await action(_repository);
            }
            catch
            {
                // 운영 데모 안정성을 위해 예외 전파 방지
            }
        });
    }
}
