using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Tasks;

namespace AsrsDemo.Wms.Orders;

/// <param name="LotNo">입고에서 비우면 자동으로 매기고, 출고에서 비우면 모든 로트가 대상이다.</param>
public sealed record OrderLineInput(string ItemCode, string? LotNo, int PalletQty);

/// <summary>할당 결과. 수량은 이번에 요청한 파렛트 수 기준이다.</summary>
public sealed record AllocationResult(string OrderNo, int RequestedQty, int AllocatedQty)
{
    public int ShortageQty => RequestedQty - AllocatedQty;
}

/// <summary>파렛트 수 기준의 진행 상황.</summary>
public sealed record OrderProgress(int PalletQty, int AllocatedQty, int CompletedQty);

public sealed record OrderRow(
    string OrderNo,
    OrderStatus Status,
    bool CancelRequested,
    int Priority,
    string RequestedBy,
    DateTime CreatedAt,
    string Summary,
    int PalletQty,
    int AllocatedQty,
    int CompletedQty)
{
    public int ShortageQty => PalletQty - AllocatedQty;

    /// <summary>완료되거나 취소되지 않은 오더.</summary>
    public bool IsOpen => Status is not (OrderStatus.Completed or OrderStatus.Cancelled);

    /// <summary>취소를 요청했고 남은 작업이 정리되기를 기다리는 중.</summary>
    public bool IsCancelling => CancelRequested && IsOpen;

    public bool CanReallocate => IsOpen && !CancelRequested && ShortageQty > 0;

    public bool CanCancel => IsOpen && !CancelRequested;
}

public sealed record OrderLineRow(
    int LineNo, string ItemCode, string ItemName, string? LotNo, int PalletQty, int AllocatedQty, int CompletedQty)
{
    public int ShortageQty => PalletQty - AllocatedQty;
}

public sealed record OrderTaskRow(
    string TaskNo,
    int LineNo,
    WorkTaskStatus Status,
    string Lpn,
    string ItemCode,
    string ItemName,
    string LotNo,
    int Qty,
    DateTime? InboundAt,
    DateTime? ExpireDate,
    string FromPos,
    string ToPos,
    int CraneNo,
    DateTime? StartedAt,
    DateTime? CompletedAt)
{
    /// <summary>아직 시작하지 않은 작업만 취소할 수 있다.</summary>
    public bool CanCancel => Status is WorkTaskStatus.Sent or WorkTaskStatus.Queued;
}

public sealed record OrderDetail(IReadOnlyList<OrderLineRow> Lines, IReadOnlyList<OrderTaskRow> Tasks);
