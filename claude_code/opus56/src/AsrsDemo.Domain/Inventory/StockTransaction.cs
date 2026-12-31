namespace AsrsDemo.Domain.Inventory;

public enum StockTransactionType
{
    /// <summary>초기 재고.</summary>
    Initial,
    Inbound,
    Outbound,
    Relocation,
}

public sealed class StockTransaction(
    StockTransactionType txType, string lpn, string itemCode, int qty, string? fromPos, string? toPos, string? taskNo, DateTime createdAt)
{
    public long TxNo { get; private set; }
    public StockTransactionType TxType { get; private set; } = txType;
    public string Lpn { get; private set; } = lpn;
    public string ItemCode { get; private set; } = itemCode;
    public int Qty { get; private set; } = qty;
    public string? FromPos { get; private set; } = fromPos;
    public string? ToPos { get; private set; } = toPos;
    public string? TaskNo { get; private set; } = taskNo;
    public DateTime CreatedAt { get; private set; } = createdAt;
}
