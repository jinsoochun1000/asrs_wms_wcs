using AsrsDemo.Domain.Inventory;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Wms.Common;
using Microsoft.EntityFrameworkCore;

namespace AsrsDemo.Wms.History;

/// <param name="FromUtc">시작 시각. 이 시각을 포함한다.</param>
/// <param name="ToUtc">끝 시각. 이 시각은 포함하지 않는다.</param>
/// <param name="Item">품목코드 또는 품명의 일부. 비어 있으면 전체.</param>
/// <param name="Type">null이면 전체.</param>
public sealed record HistoryFilter(DateTime FromUtc, DateTime ToUtc, string? Item, StockTransactionType? Type);

public sealed record HistoryRow(
    long TxNo,
    DateTime CreatedAt,
    StockTransactionType TxType,
    string Lpn,
    string ItemCode,
    string ItemName,
    string LotNo,
    int Qty,
    string? FromPos,
    string? ToPos,
    string? TaskNo);

/// <param name="TotalCount">조건에 맞는 전체 건수. 많으면 <paramref name="Rows"/>에는 최근 것만 담긴다.</param>
public sealed record HistoryResult(IReadOnlyList<HistoryRow> Rows, int TotalCount);

public sealed class HistoryService(IDbContextFactory<AsrsDbContext> contextFactory)
{
    public const int MaxRows = 2000;

    /// <summary>입출고 이력을 새것부터 찾는다.</summary>
    public async Task<HistoryResult> SearchAsync(HistoryFilter filter, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var query =
            from tx in db.StockTransactions.AsNoTracking()
            where tx.CreatedAt >= filter.FromUtc && tx.CreatedAt < filter.ToUtc
            join item in db.Items on tx.ItemCode equals item.ItemCode
            join pallet in db.Pallets on tx.Lpn equals pallet.Lpn
            select new { Tx = tx, Item = item, pallet.LotNo };
        if (filter.Type is { } type)
        {
            query = query.Where(x => x.Tx.TxType == type);
        }

        if (!string.IsNullOrWhiteSpace(filter.Item))
        {
            var pattern = SearchPattern.Contains(filter.Item);
            query = query.Where(x =>
                EF.Functions.Like(x.Item.ItemCode, pattern, SearchPattern.Escape) ||
                EF.Functions.Like(x.Item.Name, pattern, SearchPattern.Escape));
        }

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(x => x.Tx.CreatedAt).ThenByDescending(x => x.Tx.TxNo)
            .Take(MaxRows)
            .Select(x => new HistoryRow(
                x.Tx.TxNo, x.Tx.CreatedAt, x.Tx.TxType, x.Tx.Lpn, x.Item.ItemCode, x.Item.Name, x.LotNo, x.Tx.Qty,
                x.Tx.FromPos, x.Tx.ToPos, x.Tx.TaskNo))
            .ToListAsync(ct);
        return new HistoryResult(rows, total);
    }
}
