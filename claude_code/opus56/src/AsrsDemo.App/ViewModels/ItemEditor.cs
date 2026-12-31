using System.Globalization;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Items;
using AsrsDemo.Wms.Items;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AsrsDemo.App.ViewModels;

/// <summary>품목 입력 양식. 잘못 입력한 숫자가 이전 값으로 저장되지 않도록 글자 그대로 받아 저장할 때 검사한다.</summary>
public sealed partial class ItemEditor : ObservableObject
{
    public static IReadOnlyList<AbcClass> AbcClasses { get; } = Enum.GetValues<AbcClass>();

    public static IReadOnlyList<HeightClass> HeightClasses { get; } = Enum.GetValues<HeightClass>();

    public ItemEditor()
    {
        IsNew = true;
        ItemCode = "";
        Name = "";
        AbcClass = AbcClass.C;
        UnitWeight = "";
        QtyPerPallet = "";
        ShelfLifeDays = "";
        SafetyStock = "0";
    }

    public ItemEditor(ItemRow row)
    {
        ItemCode = row.ItemCode;
        Name = row.Name;
        AbcClass = row.AbcClass;
        UnitWeight = row.UnitWeight.ToString(CultureInfo.CurrentCulture);
        QtyPerPallet = row.QtyPerPallet.ToString(CultureInfo.CurrentCulture);
        HeightClass = row.HeightClass;
        ShelfLifeDays = row.ShelfLifeDays?.ToString(CultureInfo.CurrentCulture) ?? "";
        SafetyStock = row.SafetyStock.ToString(CultureInfo.CurrentCulture);
    }

    public bool IsNew { get; }

    public string Title => IsNew ? "새 품목" : "품목 수정";

    [ObservableProperty]
    public partial string ItemCode { get; set; }

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial AbcClass AbcClass { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PalletWeightText))]
    public partial string UnitWeight { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PalletWeightText))]
    public partial string QtyPerPallet { get; set; }

    [ObservableProperty]
    public partial HeightClass HeightClass { get; set; }

    [ObservableProperty]
    public partial string ShelfLifeDays { get; set; }

    [ObservableProperty]
    public partial string SafetyStock { get; set; }

    public string PalletWeightText =>
        TryParse(UnitWeight, out double weight) && TryParse(QtyPerPallet, out int qty)
            ? $"파렛트 중량 {weight * qty:N1} kg"
            : "파렛트 중량 -";

    /// <exception cref="BusinessRuleException">입력이 잘못된 경우.</exception>
    public ItemInput ToInput()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(ItemCode))
        {
            errors.Add("품목코드를 입력하세요.");
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            errors.Add("품명을 입력하세요.");
        }

        if (!TryParse(UnitWeight, out double unitWeight) || unitWeight <= 0)
        {
            errors.Add("낱개 중량은 0보다 큰 숫자여야 합니다.");
        }

        if (!TryParse(QtyPerPallet, out int qtyPerPallet) || qtyPerPallet <= 0)
        {
            errors.Add("파렛트당 수량은 1 이상의 정수여야 합니다.");
        }

        int? shelfLifeDays = null;
        if (!string.IsNullOrWhiteSpace(ShelfLifeDays))
        {
            if (TryParse(ShelfLifeDays, out int days) && days > 0)
            {
                shelfLifeDays = days;
            }
            else
            {
                errors.Add("유통기한은 1 이상의 정수여야 합니다. 없으면 비워 두세요.");
            }
        }

        if (!TryParse(SafetyStock, out int safetyStock) || safetyStock < 0)
        {
            errors.Add("안전재고는 0 이상의 정수여야 합니다.");
        }

        return errors.Count == 0
            ? new ItemInput(
                ItemCode.Trim(), Name.Trim(), AbcClass, unitWeight, qtyPerPallet, HeightClass, shelfLifeDays, safetyStock)
            : throw new BusinessRuleException(string.Join(" ", errors));
    }

    private static bool TryParse(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) && double.IsFinite(value);

    private static bool TryParse(string text, out int value) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out value);
}
