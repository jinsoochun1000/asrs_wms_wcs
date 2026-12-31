using SmartWmsWcs.Domain.Enums;

namespace SmartWmsWcs.Domain.Entities;

/// <summary>
/// TB_ITEM_MASTER - 품목/화물 마스터
/// </summary>
public class ItemMaster
{
    public string SkuCode { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public AbcClass AbcClass { get; set; } = AbcClass.B;
    public int SafetyStock { get; set; }
    public double MaxLoadWeightKg { get; set; } = 1000.0;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}
