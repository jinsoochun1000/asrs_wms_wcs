namespace AsrsDemo.Domain.Items;

public sealed class Item
{
    public Item(
        string itemCode,
        string name,
        AbcClass abcClass,
        double unitWeight,
        int qtyPerPallet,
        HeightClass heightClass,
        int? shelfLifeDays,
        int safetyStock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemCode);
        ItemCode = itemCode;
        Name = "";
        Update(name, abcClass, unitWeight, qtyPerPallet, heightClass, shelfLifeDays, safetyStock);
    }

    public string ItemCode { get; private set; }
    public string Name { get; private set; }
    public AbcClass AbcClass { get; private set; }

    /// <summary>낱개 중량(kg).</summary>
    public double UnitWeight { get; private set; }

    /// <summary>파렛트 1장에 싣는 낱개 수량.</summary>
    public int QtyPerPallet { get; private set; }

    public HeightClass HeightClass { get; private set; }

    /// <summary>유통기한이 없는 품목이면 null.</summary>
    public int? ShelfLifeDays { get; private set; }

    /// <summary>안전재고(파렛트).</summary>
    public int SafetyStock { get; private set; }

    public double PalletWeight => UnitWeight * QtyPerPallet;

    public void Update(
        string name,
        AbcClass abcClass,
        double unitWeight,
        int qtyPerPallet,
        HeightClass heightClass,
        int? shelfLifeDays,
        int safetyStock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(unitWeight);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(qtyPerPallet);
        ArgumentOutOfRangeException.ThrowIfNegative(safetyStock);
        if (shelfLifeDays is { } days)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(days, nameof(shelfLifeDays));
        }

        Name = name;
        AbcClass = abcClass;
        UnitWeight = unitWeight;
        QtyPerPallet = qtyPerPallet;
        HeightClass = heightClass;
        ShelfLifeDays = shelfLifeDays;
        SafetyStock = safetyStock;
    }
}
