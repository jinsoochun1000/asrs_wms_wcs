using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Items;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Wms.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.Wms.Items;

public sealed class ItemService(IDbContextFactory<AsrsDbContext> contextFactory, ILogger<ItemService> logger)
{
    /// <param name="search">품목코드 또는 품명의 일부. 비어 있으면 전체.</param>
    public async Task<IReadOnlyList<ItemRow>> SearchAsync(string? search, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var items = db.Items.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = SearchPattern.Contains(search);
            items = items.Where(i =>
                EF.Functions.Like(i.ItemCode, pattern, SearchPattern.Escape) ||
                EF.Functions.Like(i.Name, pattern, SearchPattern.Escape));
        }

        return await items
            .OrderBy(i => i.ItemCode)
            .Select(i => new ItemRow(
                i.ItemCode, i.Name, i.AbcClass, i.UnitWeight, i.QtyPerPallet, i.HeightClass, i.ShelfLifeDays, i.SafetyStock,
                db.Pallets.Count(p => p.ItemCode == i.ItemCode && p.PositionType == PalletPositionType.Rack)))
            .ToListAsync(ct);
    }

    public async Task CreateAsync(ItemInput input, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        if (await db.Items.AnyAsync(i => i.ItemCode == input.ItemCode, ct))
        {
            throw new BusinessRuleException($"품목코드 {input.ItemCode}은(는) 이미 등록되어 있습니다.");
        }

        db.Add(new Item(
            input.ItemCode, input.Name, input.AbcClass, input.UnitWeight, input.QtyPerPallet,
            input.HeightClass, input.ShelfLifeDays, input.SafetyStock));
        await db.SaveChangesAsync(ct);
        logger.LogInformation("품목 등록: {ItemCode}", input.ItemCode);
    }

    /// <summary>품목 정보를 바꾼다. 이미 입고된 파렛트의 수량, 중량, 유통기한은 바뀌지 않는다.</summary>
    public async Task UpdateAsync(ItemInput input, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var item = await FindAsync(db, input.ItemCode, ct);
        item.Update(
            input.Name, input.AbcClass, input.UnitWeight, input.QtyPerPallet,
            input.HeightClass, input.ShelfLifeDays, input.SafetyStock);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("품목 수정: {ItemCode}", input.ItemCode);
    }

    /// <summary>재고, 오더, 입출고 이력이 한 번도 없었던 품목만 삭제한다.</summary>
    public async Task DeleteAsync(string itemCode, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var item = await FindAsync(db, itemCode, ct);
        if (await db.Pallets.AnyAsync(p => p.ItemCode == itemCode, ct)
            || await db.WorkOrderLines.AnyAsync(l => l.ItemCode == itemCode, ct)
            || await db.StockTransactions.AnyAsync(t => t.ItemCode == itemCode, ct))
        {
            throw new BusinessRuleException($"품목 {itemCode}은(는) 재고, 오더 또는 입출고 이력이 있어 삭제할 수 없습니다.");
        }

        db.Remove(item);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("품목 삭제: {ItemCode}", itemCode);
    }

    private static async Task<Item> FindAsync(AsrsDbContext db, string itemCode, CancellationToken ct) =>
        await db.Items.SingleOrDefaultAsync(i => i.ItemCode == itemCode, ct)
        ?? throw new BusinessRuleException($"품목 {itemCode}을(를) 찾을 수 없습니다. 목록을 새로고침하세요.");
}
