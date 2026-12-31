namespace SmartWmsWcs.Domain.Entities;

/// <summary>
/// TB_INVENTORY - 현재고 및 LOT/유통기한
/// </summary>
public class Inventory
{
    public long InventoryId { get; set; }
    public string LocationId { get; set; } = string.Empty;
    public string SkuCode { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public string LotNo { get; set; } = string.Empty;
    public DateTime ExpiryDate { get; set; }
    public DateTime InboundDate { get; set; } = DateTime.Now;
    public double WeightKg { get; set; } = 250.0;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    // Navigation convenience
    public ItemMaster? Item { get; set; }
    public Location? Location { get; set; }
}
