using SmartWmsWcs.Application.Models;
using SmartWmsWcs.Application.Policies;
using SmartWmsWcs.Domain.Entities;
using SmartWmsWcs.Domain.Enums;
using SmartWmsWcs.Domain.Interfaces;

namespace SmartWmsWcs.Application.Services;

public class WmsService
{
    private readonly WarehouseStateStore _store;
    private readonly IWmsRepository _repository;
    private readonly ILogWriter _logger;
    private readonly WarehouseConfig _config;

    private readonly Dictionary<PutawayPolicyType, IPutawayPolicy> _putawayPolicies;
    private readonly Dictionary<PickingPolicyType, IPickingPolicy> _pickingPolicies;
    private readonly Random _rng = new();

    public PutawayPolicyType CurrentPutawayPolicy { get; private set; } = PutawayPolicyType.AbcClass;
    public PickingPolicyType CurrentPickingPolicy { get; private set; } = PickingPolicyType.Fefo;

    public WmsService(
        WarehouseStateStore store,
        IWmsRepository repository,
        ILogWriter logger,
        WarehouseConfig config)
    {
        _store = store;
        _repository = repository;
        _logger = logger;
        _config = config;

        _putawayPolicies = new Dictionary<PutawayPolicyType, IPutawayPolicy>
        {
            [PutawayPolicyType.Nearest] = new NearestPutawayPolicy(),
            [PutawayPolicyType.AbcClass] = new AbcClassPutawayPolicy(),
            [PutawayPolicyType.RandomUniform] = new RandomUniformPutawayPolicy(),
            [PutawayPolicyType.LevelAisleBalance] = new BalancingPutawayPolicy()
        };

        _pickingPolicies = new Dictionary<PickingPolicyType, IPickingPolicy>
        {
            [PickingPolicyType.Fifo] = new FifoPickingPolicy(),
            [PickingPolicyType.Fefo] = new FefoPickingPolicy(),
            [PickingPolicyType.Nearest] = new NearestPickingPolicy()
        };
    }

    public void SetPutawayPolicy(PutawayPolicyType policy)
    {
        if (CurrentPutawayPolicy == policy) return;
        CurrentPutawayPolicy = policy;
        _logger.Write(EventLogLevel.Policy, "WMS_POLICY", $"입고 셀 선정 정책 변경: {policy}");
    }

    public void SetPickingPolicy(PickingPolicyType policy)
    {
        if (CurrentPickingPolicy == policy) return;
        CurrentPickingPolicy = policy;
        _logger.Write(EventLogLevel.Policy, "WMS_POLICY", $"출고 화물 선정 정책 변경: {policy}");
    }

    public (bool Success, string Message, WmsOrder? Order) CreateInboundOrder(
        string skuCode,
        int quantity,
        string? lotNo = null,
        DateTime? expiryDate = null,
        int priority = 5,
        SchedulingPolicyType schedulingPolicy = SchedulingPolicyType.DualCommand)
    {
        if (quantity <= 0)
            return (false, "수량은 1 이상이어야 합니다.", null);

        lock (_store.SyncRoot)
        {
            if (!_store.Items.TryGetValue(skuCode, out var item))
                return (false, $"존재하지 않는 SKU: {skuCode}", null);

            var emptyLocations = _store.Locations.Values
                .Where(l => l.Status == LocationStatus.Empty)
                .ToList();

            if (emptyLocations.Count == 0)
                return (false, "입고 가능한 빈 셀이 없습니다.", null);

            var policy = _putawayPolicies[CurrentPutawayPolicy];
            var selected = policy.SelectLocation(item, emptyLocations, _store.Locations.Values.ToList(), _config);
            if (selected is null)
                return (false, "정책에 맞는 적정 셀을 찾지 못했습니다.", null);

            string resolvedLot = string.IsNullOrWhiteSpace(lotNo)
                ? $"LOT-{DateTime.Now:yyMMdd}-{_rng.Next(100, 999)}"
                : lotNo.Trim();
            DateTime resolvedExpiry = expiryDate ?? DateTime.Now.AddDays(item.AbcClass == AbcClass.A ? 90 : (item.AbcClass == AbcClass.B ? 180 : 300));

            string orderId = $"IN-{DateTime.Now:HHmmssfff}-{_rng.Next(10, 99)}";
            string taskId = $"TK-{orderId}";

            selected.Status = LocationStatus.ReservedIn;
            selected.UpdatedAt = DateTime.Now;

            var order = new WmsOrder
            {
                OrderId = orderId,
                OrderType = OrderType.Inbound,
                SkuCode = item.SkuCode,
                Quantity = quantity,
                LotNo = resolvedLot,
                ExpiryDate = resolvedExpiry,
                Priority = priority,
                Status = OrderStatus.Assigned,
                TargetLocationId = selected.LocationId,
                CreatedAt = DateTime.Now
            };

            var task = new WcsTask
            {
                TaskId = taskId,
                OrderId = orderId,
                Aisle = selected.Aisle,
                TaskType = WcsTaskType.Inbound,
                Status = WcsTaskStatus.Queued,
                SkuCode = item.SkuCode,
                Quantity = quantity,
                LotNo = resolvedLot,
                ExpiryDate = resolvedExpiry,
                SourceLocationId = $"IB-A{selected.Aisle:00}",
                SourceBay = _config.InboundPortBay,
                SourceLevel = _config.InboundPortLevel,
                DestLocationId = selected.LocationId,
                DestBay = selected.Bay,
                DestLevel = selected.Level,
                Priority = priority,
                SchedulingPolicy = schedulingPolicy,
                PutawayPolicy = CurrentPutawayPolicy,
                PickingPolicy = CurrentPickingPolicy,
                CreatedAt = DateTime.Now
            };

            _store.Orders[order.OrderId] = order;
            _store.Tasks[task.TaskId] = task;

            _store.PersistFireAndForget(async repo =>
            {
                await repo.UpdateLocationAsync(selected);
                await repo.AddOrderAsync(order);
                await repo.AddTaskAsync(task);
            });

            _logger.Write(EventLogLevel.Info, "WMS_IN",
                $"입고 지시 생성 [{item.SkuCode} x{quantity}] → {selected.LocationId} (정책: {CurrentPutawayPolicy})",
                selected.Aisle);

            return (true, $"입고 오더 생성 완료: {selected.LocationId}", order);
        }
    }

    public (bool Success, string Message, WmsOrder? Order) CreateOutboundOrder(
        string skuCode,
        int quantity,
        int priority = 5,
        SchedulingPolicyType schedulingPolicy = SchedulingPolicyType.DualCommand)
    {
        if (quantity <= 0)
            return (false, "수량은 1 이상이어야 합니다.", null);

        lock (_store.SyncRoot)
        {
            var candidates = _store.Inventories.Values
                .Where(inv => inv.SkuCode.Equals(skuCode, StringComparison.OrdinalIgnoreCase)
                              && _store.Locations.TryGetValue(inv.LocationId, out var loc)
                              && loc.Status == LocationStatus.Occupied)
                .ToList();

            if (candidates.Count == 0)
                return (false, $"출고 가능한 재고가 없습니다: {skuCode}", null);

            var policy = _pickingPolicies[CurrentPickingPolicy];
            var selectedInv = policy.SelectInventory(skuCode, candidates, _store.Locations, _store.Cranes, _config);
            if (selectedInv is null || !_store.Locations.TryGetValue(selectedInv.LocationId, out var loc))
                return (false, "출고 화물 선정에 실패했습니다.", null);

            int pickQty = Math.Min(quantity, selectedInv.Quantity);
            string orderId = $"OUT-{DateTime.Now:HHmmssfff}-{_rng.Next(10, 99)}";
            string taskId = $"TK-{orderId}";

            loc.Status = LocationStatus.ReservedOut;
            loc.UpdatedAt = DateTime.Now;

            var order = new WmsOrder
            {
                OrderId = orderId,
                OrderType = OrderType.Outbound,
                SkuCode = selectedInv.SkuCode,
                Quantity = pickQty,
                LotNo = selectedInv.LotNo,
                ExpiryDate = selectedInv.ExpiryDate,
                Priority = priority,
                Status = OrderStatus.Assigned,
                TargetLocationId = loc.LocationId,
                CreatedAt = DateTime.Now
            };

            var task = new WcsTask
            {
                TaskId = taskId,
                OrderId = orderId,
                Aisle = loc.Aisle,
                TaskType = WcsTaskType.Outbound,
                Status = WcsTaskStatus.Queued,
                SkuCode = selectedInv.SkuCode,
                Quantity = pickQty,
                LotNo = selectedInv.LotNo,
                ExpiryDate = selectedInv.ExpiryDate,
                SourceLocationId = loc.LocationId,
                SourceBay = loc.Bay,
                SourceLevel = loc.Level,
                DestLocationId = $"OB-A{loc.Aisle:00}",
                DestBay = _config.OutboundPortBay,
                DestLevel = _config.OutboundPortLevel,
                Priority = priority,
                SchedulingPolicy = schedulingPolicy,
                PutawayPolicy = CurrentPutawayPolicy,
                PickingPolicy = CurrentPickingPolicy,
                CreatedAt = DateTime.Now
            };

            _store.Orders[order.OrderId] = order;
            _store.Tasks[task.TaskId] = task;

            _store.PersistFireAndForget(async repo =>
            {
                await repo.UpdateLocationAsync(loc);
                await repo.AddOrderAsync(order);
                await repo.AddTaskAsync(task);
            });

            _logger.Write(EventLogLevel.Info, "WMS_OUT",
                $"출고 지시 생성 [{selectedInv.SkuCode} x{pickQty}, LOT:{selectedInv.LotNo}] ← {loc.LocationId} (정책: {CurrentPickingPolicy})",
                loc.Aisle);

            return (true, $"출고 오더 생성 완료: {loc.LocationId}", order);
        }
    }

    public int GenerateRandomScenarioOrders(int count, SchedulingPolicyType schedulingPolicy)
    {
        int created = 0;
        List<ItemMaster> items;
        lock (_store.SyncRoot)
        {
            items = _store.Items.Values.ToList();
        }
        if (items.Count == 0) return 0;

        for (int i = 0; i < count; i++)
        {
            var item = items[_rng.Next(items.Count)];
            bool doInbound = _rng.NextDouble() < 0.52;
            if (doInbound)
            {
                var res = CreateInboundOrder(item.SkuCode, _rng.Next(10, 80), priority: _rng.Next(1, 9), schedulingPolicy: schedulingPolicy);
                if (res.Success) created++;
            }
            else
            {
                var res = CreateOutboundOrder(item.SkuCode, _rng.Next(10, 60), priority: _rng.Next(1, 9), schedulingPolicy: schedulingPolicy);
                if (res.Success) created++;
                else
                {
                    var fallback = CreateInboundOrder(item.SkuCode, _rng.Next(10, 80), priority: _rng.Next(1, 9), schedulingPolicy: schedulingPolicy);
                    if (fallback.Success) created++;
                }
            }
        }
        return created;
    }

    public (bool Success, string Message) ToggleBlockLocation(string locationId)
    {
        lock (_store.SyncRoot)
        {
            if (!_store.Locations.TryGetValue(locationId, out var loc))
                return (false, "셀을 찾을 수 없습니다.");

            if (loc.Status == LocationStatus.Blocked)
            {
                bool hasInv = _store.Inventories.Values.Any(i => i.LocationId == locationId);
                loc.Status = hasInv ? LocationStatus.Occupied : LocationStatus.Empty;
                loc.Note = null;
                _logger.Write(EventLogLevel.Info, "WMS_LOC", $"셀 점검 해제: {locationId} → {loc.Status}", loc.Aisle);
            }
            else if (loc.Status is LocationStatus.Empty or LocationStatus.Occupied or LocationStatus.Fault)
            {
                loc.Status = LocationStatus.Blocked;
                loc.Note = "사용자 수동 차단";
                _logger.Write(EventLogLevel.Warning, "WMS_LOC", $"셀 사용불가/점검 차단: {locationId}", loc.Aisle);
            }
            else
            {
                return (false, $"예약 상태({loc.Status}) 셀은 차단할 수 없습니다.");
            }

            _store.PersistFireAndForget(repo => repo.UpdateLocationAsync(loc));
            return (true, $"{locationId} 상태 변경: {loc.Status}");
        }
    }

    public List<ItemMaster> GetItems()
    {
        lock (_store.SyncRoot)
            return _store.Items.Values.OrderBy(i => i.SkuCode).ToList();
    }

    public List<InventoryRowDto> GetInventoryRows(string? search = null)
    {
        lock (_store.SyncRoot)
        {
            var query = _store.Inventories.Values.Select(inv =>
            {
                _store.Items.TryGetValue(inv.SkuCode, out var item);
                _store.Locations.TryGetValue(inv.LocationId, out var loc);
                return new InventoryRowDto
                {
                    InventoryId = inv.InventoryId,
                    LocationId = inv.LocationId,
                    Aisle = loc?.Aisle ?? 0,
                    SkuCode = inv.SkuCode,
                    ItemName = item?.ItemName ?? inv.SkuCode,
                    AbcClass = item?.AbcClass ?? AbcClass.B,
                    Quantity = inv.Quantity,
                    LotNo = inv.LotNo,
                    InboundDate = inv.InboundDate,
                    ExpiryDate = inv.ExpiryDate,
                    WeightKg = inv.WeightKg
                };
            });

            if (!string.IsNullOrWhiteSpace(search))
            {
                string key = search.Trim();
                query = query.Where(r =>
                    r.LocationId.Contains(key, StringComparison.OrdinalIgnoreCase) ||
                    r.SkuCode.Contains(key, StringComparison.OrdinalIgnoreCase) ||
                    r.ItemName.Contains(key, StringComparison.OrdinalIgnoreCase) ||
                    r.LotNo.Contains(key, StringComparison.OrdinalIgnoreCase));
            }

            return query.OrderBy(r => r.LocationId).ToList();
        }
    }

    public List<WmsOrder> GetRecentOrders(int count = 200)
    {
        lock (_store.SyncRoot)
            return _store.Orders.Values.OrderByDescending(o => o.CreatedAt).Take(count).ToList();
    }

    public async Task<bool> SaveItemAsync(ItemMaster item)
    {
        await _repository.UpsertItemAsync(item);
        lock (_store.SyncRoot)
        {
            _store.Items[item.SkuCode] = item;
        }
        _logger.Write(EventLogLevel.Info, "WMS_ITEM", $"품목 마스터 저장: {item.SkuCode} ({item.ItemName})");
        return true;
    }
}
