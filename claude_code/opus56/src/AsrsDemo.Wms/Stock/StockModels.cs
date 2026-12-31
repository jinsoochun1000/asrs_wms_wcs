using AsrsDemo.Domain.Items;
using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Wms.Stock;

/// <summary>재고 검색 조건. 비어 있는 항목은 조건에서 제외하고, 나머지는 모두 만족해야 한다.</summary>
public sealed record StockFilter(
    string? Item = null, string? LotNo = null, string? Lpn = null, string? LocationCode = null, bool HoldOnly = false);

public sealed record StockRow(
    string Lpn,
    string ItemCode,
    string ItemName,
    AbcClass AbcClass,
    string LotNo,
    int Qty,
    double Weight,
    DateTime InboundAt,
    DateTime? ExpireDate,
    int AgeDays,
    string LocationCode,
    LocationStatus LocationStatus,
    bool IsLocationBlocked,
    bool HoldFlag,
    bool IsExpired);
