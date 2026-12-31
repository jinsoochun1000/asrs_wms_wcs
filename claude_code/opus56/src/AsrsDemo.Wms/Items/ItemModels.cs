using AsrsDemo.Domain.Items;

namespace AsrsDemo.Wms.Items;

/// <param name="StockPallets">랙에 있는 파렛트 수.</param>
public sealed record ItemRow(
    string ItemCode,
    string Name,
    AbcClass AbcClass,
    double UnitWeight,
    int QtyPerPallet,
    HeightClass HeightClass,
    int? ShelfLifeDays,
    int SafetyStock,
    int StockPallets)
{
    public double PalletWeight => UnitWeight * QtyPerPallet;

    public bool IsBelowSafetyStock => StockPallets < SafetyStock;
}

public sealed record ItemInput(
    string ItemCode,
    string Name,
    AbcClass AbcClass,
    double UnitWeight,
    int QtyPerPallet,
    HeightClass HeightClass,
    int? ShelfLifeDays,
    int SafetyStock);
