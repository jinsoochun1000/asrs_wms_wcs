using SmartWmsWcs.Domain.Enums;

namespace SmartWmsWcs.Domain.Entities;

/// <summary>
/// TB_WMS_ORDER - 입출고 지시 오더
/// </summary>
public class WmsOrder
{
    public string OrderId { get; set; } = string.Empty;
    public OrderType OrderType { get; set; }
    public string SkuCode { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public string? LotNo { get; set; }
    public DateTime? ExpiryDate { get; set; }
    public int Priority { get; set; } = 5;
    public OrderStatus Status { get; set; } = OrderStatus.Pending;
    public string? TargetLocationId { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? CompletedAt { get; set; }
}
