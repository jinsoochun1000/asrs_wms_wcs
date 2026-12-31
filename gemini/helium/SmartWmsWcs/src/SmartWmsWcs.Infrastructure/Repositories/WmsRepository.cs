using Microsoft.EntityFrameworkCore;
using SmartWmsWcs.Domain.Entities;
using SmartWmsWcs.Domain.Enums;
using SmartWmsWcs.Domain.Interfaces;
using SmartWmsWcs.Infrastructure.Persistence;

namespace SmartWmsWcs.Infrastructure.Repositories;

public class WmsRepository : IWmsRepository
{
    private readonly IDbContextFactory<WmsDbContext> _factory;

    public WmsRepository(IDbContextFactory<WmsDbContext> factory)
    {
        _factory = factory;
    }

    public async Task<List<ItemMaster>> GetItemsAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.Items.AsNoTracking().OrderBy(i => i.SkuCode).ToListAsync();
    }

    public async Task UpsertItemAsync(ItemMaster item)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var existing = await db.Items.FindAsync(item.SkuCode);
        if (existing is null)
            db.Items.Add(item);
        else
            db.Entry(existing).CurrentValues.SetValues(item);
        await db.SaveChangesAsync();
    }

    public async Task<List<Location>> GetLocationsAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.Locations.AsNoTracking()
            .OrderBy(l => l.Aisle).ThenBy(l => l.Side).ThenBy(l => l.Bay).ThenBy(l => l.Level)
            .ToListAsync();
    }

    public async Task UpdateLocationAsync(Location location)
    {
        await using var db = await _factory.CreateDbContextAsync();
        location.UpdatedAt = DateTime.Now;
        db.Locations.Update(location);
        await db.SaveChangesAsync();
    }

    public async Task<List<Inventory>> GetInventoriesAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.Inventories.AsNoTracking()
            .Include(i => i.Item)
            .Include(i => i.Location)
            .OrderBy(i => i.LocationId)
            .ToListAsync();
    }

    public async Task AddInventoryAsync(Inventory inventory)
    {
        await using var db = await _factory.CreateDbContextAsync();
        inventory.Item = null;
        inventory.Location = null;
        inventory.UpdatedAt = DateTime.Now;
        db.Inventories.Add(inventory);
        await db.SaveChangesAsync();
    }

    public async Task UpdateInventoryAsync(Inventory inventory)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var existing = await db.Inventories.FindAsync(inventory.InventoryId);
        if (existing is null) return;
        existing.Quantity = inventory.Quantity;
        existing.LotNo = inventory.LotNo;
        existing.ExpiryDate = inventory.ExpiryDate;
        existing.WeightKg = inventory.WeightKg;
        existing.UpdatedAt = DateTime.Now;
        await db.SaveChangesAsync();
    }

    public async Task DeleteInventoryAsync(long inventoryId)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var existing = await db.Inventories.FindAsync(inventoryId);
        if (existing is null) return;
        db.Inventories.Remove(existing);
        await db.SaveChangesAsync();
    }

    public async Task<List<WmsOrder>> GetOrdersAsync(int maxCount = 500)
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.Orders.AsNoTracking()
            .OrderByDescending(o => o.CreatedAt)
            .Take(maxCount)
            .ToListAsync();
    }

    public async Task AddOrderAsync(WmsOrder order)
    {
        await using var db = await _factory.CreateDbContextAsync();
        db.Orders.Add(order);
        await db.SaveChangesAsync();
    }

    public async Task UpdateOrderAsync(WmsOrder order)
    {
        await using var db = await _factory.CreateDbContextAsync();
        db.Orders.Update(order);
        await db.SaveChangesAsync();
    }

    public async Task<List<WcsTask>> GetTasksAsync(int maxCount = 500)
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.Tasks.AsNoTracking()
            .OrderByDescending(t => t.CreatedAt)
            .Take(maxCount)
            .ToListAsync();
    }

    public async Task<List<WcsTask>> GetUnfinishedTasksAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.Tasks.AsNoTracking()
            .Where(t => t.Status == WcsTaskStatus.Queued || t.Status == WcsTaskStatus.Active || t.Status == WcsTaskStatus.Error)
            .OrderBy(t => t.CreatedAt)
            .ToListAsync();
    }

    public async Task AddTaskAsync(WcsTask task)
    {
        await using var db = await _factory.CreateDbContextAsync();
        db.Tasks.Add(task);
        await db.SaveChangesAsync();
    }

    public async Task UpdateTaskAsync(WcsTask task)
    {
        await using var db = await _factory.CreateDbContextAsync();
        db.Tasks.Update(task);
        await db.SaveChangesAsync();
    }

    public async Task<List<CraneStatus>> GetCraneStatusesAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.CraneStatuses.AsNoTracking().OrderBy(c => c.Aisle).ToListAsync();
    }

    public async Task UpdateCraneStatusAsync(CraneStatus status)
    {
        await using var db = await _factory.CreateDbContextAsync();
        status.UpdatedAt = DateTime.Now;
        db.CraneStatuses.Update(status);
        await db.SaveChangesAsync();
    }

    public async Task SaveCraneStatusesAsync(IEnumerable<CraneStatus> statuses)
    {
        await using var db = await _factory.CreateDbContextAsync();
        foreach (var s in statuses)
        {
            s.UpdatedAt = DateTime.Now;
            db.CraneStatuses.Update(s);
        }
        await db.SaveChangesAsync();
    }

    public async Task<List<EventLog>> GetEventLogsAsync(int count = 200)
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.EventLogs.AsNoTracking()
            .OrderByDescending(l => l.Timestamp)
            .Take(count)
            .ToListAsync();
    }

    public async Task AddEventLogAsync(EventLog log)
    {
        await using var db = await _factory.CreateDbContextAsync();
        db.EventLogs.Add(log);
        await db.SaveChangesAsync();
    }
}
