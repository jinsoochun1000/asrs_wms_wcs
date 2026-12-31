using AsrsDemo.Domain.Items;
using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Wms.Racks;

/// <param name="Pallet">셀에 있는 파렛트. 없으면 null.</param>
public sealed record RackCell(
    string LocationCode,
    int Aisle,
    RackSide Side,
    int Bay,
    int Level,
    LocationStatus Status,
    bool IsBlocked,
    string? BlockReason,
    double MaxWeight,
    HeightClass HeightClass,
    AbcClass Zone,
    RackPallet? Pallet);

public sealed record RackPallet(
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
    bool HoldFlag);
