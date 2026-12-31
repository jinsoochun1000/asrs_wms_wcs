namespace AsrsDemo.Domain.Orders;

/// <summary>오더 품목 행. 수량은 모두 파렛트 단위이며 <see cref="WorkOrder"/>를 통해서만 바꾼다.</summary>
public sealed class WorkOrderLine
{
    internal WorkOrderLine(string orderNo, int lineNo, string itemCode, string? lotNo, int palletQty)
    {
        OrderNo = orderNo;
        LineNo = lineNo;
        ItemCode = itemCode;
        LotNo = lotNo;
        PalletQty = palletQty;
    }

    public string OrderNo { get; private set; }
    public int LineNo { get; private set; }
    public string ItemCode { get; private set; }
    public string? LotNo { get; private set; }
    public int PalletQty { get; private set; }

    /// <summary>할당 누계. 완료된 수량도 포함한다.</summary>
    public int AllocatedQty { get; private set; }

    public int CompletedQty { get; private set; }

    public int ShortageQty => PalletQty - AllocatedQty;

    /// <summary>할당됐지만 아직 끝나지 않은 수량.</summary>
    public int OutstandingQty => AllocatedQty - CompletedQty;

    internal void Allocate(int qty) => AllocatedQty += qty;

    internal void Release()
    {
        EnsureOutstanding();
        AllocatedQty--;
    }

    internal void Complete()
    {
        EnsureOutstanding();
        CompletedQty++;
    }

    private void EnsureOutstanding()
    {
        if (OutstandingQty <= 0)
        {
            throw new InvalidOperationException($"오더 {OrderNo}의 {LineNo}번 행에 진행 중인 할당이 없습니다.");
        }
    }
}
