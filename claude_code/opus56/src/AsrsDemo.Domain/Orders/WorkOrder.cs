using AsrsDemo.Domain.Common;

namespace AsrsDemo.Domain.Orders;

public sealed class WorkOrder
{
    public const int MinPriority = 1;
    public const int MaxPriority = 9;

    private static readonly StateTransitions<OrderStatus> Transitions = new(new Dictionary<OrderStatus, OrderStatus[]>
    {
        [OrderStatus.Created] = [OrderStatus.Allocated, OrderStatus.PartiallyAllocated, OrderStatus.Cancelled],
        [OrderStatus.Allocated] = [OrderStatus.InProgress, OrderStatus.PartiallyAllocated, OrderStatus.Cancelled],
        [OrderStatus.PartiallyAllocated] = [OrderStatus.Allocated, OrderStatus.InProgress, OrderStatus.Cancelled],
        // InProgress → PartiallyAllocated: 할당분은 모두 끝났지만 부족분이 남은 경우
        [OrderStatus.InProgress] = [OrderStatus.Completed, OrderStatus.PartiallyAllocated],
    });

    private readonly List<WorkOrderLine> _lines = [];

    public WorkOrder(string orderNo, OrderType orderType, int priority, string requestedBy, DateTime createdAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(orderNo);
        ArgumentOutOfRangeException.ThrowIfLessThan(priority, MinPriority);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(priority, MaxPriority);
        OrderNo = orderNo;
        OrderType = orderType;
        Priority = priority;
        RequestedBy = requestedBy;
        CreatedAt = createdAt;
    }

    public string OrderNo { get; private set; }
    public OrderType OrderType { get; private set; }

    /// <summary>1~9. 9가 긴급.</summary>
    public int Priority { get; private set; }

    public OrderStatus Status { get; private set; } = OrderStatus.Created;
    public string RequestedBy { get; private set; }
    public DateTime CreatedAt { get; private set; }

    /// <summary>오더 취소를 요청했고 남은 작업이 정리되기를 기다리는 중이면 true.</summary>
    public bool CancelRequested { get; private set; }

    public IReadOnlyList<WorkOrderLine> Lines => _lines;

    public int ShortageQty => _lines.Sum(l => l.ShortageQty);

    public void AddLine(string itemCode, string? lotNo, int palletQty)
    {
        if (Status != OrderStatus.Created)
        {
            throw new InvalidOperationException($"오더 {OrderNo}은(는) {Status} 상태라 행을 추가할 수 없습니다.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(itemCode);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(palletQty);
        _lines.Add(new WorkOrderLine(OrderNo, _lines.Count + 1, itemCode, lotNo, palletQty));
    }

    /// <summary>할당 결과를 반영한다. 부족하면 PartiallyAllocated가 되며, 이후 다시 호출해 재할당할 수 있다.</summary>
    /// <param name="qtyByLine">행 번호별로 이번에 새로 할당한 파렛트 수.</param>
    public void Allocate(IReadOnlyDictionary<int, int> qtyByLine)
    {
        if (Status is not (OrderStatus.Created or OrderStatus.PartiallyAllocated or OrderStatus.InProgress))
        {
            throw new InvalidStateTransitionException($"오더 {OrderNo}", Status, OrderStatus.Allocated);
        }

        if (CancelRequested)
        {
            throw new InvalidOperationException($"오더 {OrderNo}은(는) 취소 중이라 할당할 수 없습니다.");
        }

        if (_lines.Count == 0)
        {
            throw new InvalidOperationException($"오더 {OrderNo}에 품목 행이 없습니다.");
        }

        // 일부 행만 반영된 채 실패하지 않도록 모두 확인한 뒤 적용한다.
        var allocations = qtyByLine.Select(p => (Line: GetLine(p.Key), Qty: p.Value)).ToList();
        foreach (var (line, qty) in allocations)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(qty, nameof(qtyByLine));
            ArgumentOutOfRangeException.ThrowIfGreaterThan(qty, line.ShortageQty, nameof(qtyByLine));
        }

        foreach (var (line, qty) in allocations)
        {
            line.Allocate(qty);
        }

        if (Status != OrderStatus.InProgress)
        {
            SetStatus(ShortageQty == 0 ? OrderStatus.Allocated : OrderStatus.PartiallyAllocated);
        }
    }

    /// <summary>오더에 속한 작업이 시작될 때마다 호출한다. 이미 진행 중이면 상태를 유지한다.</summary>
    public void Start()
    {
        if (Status == OrderStatus.InProgress)
        {
            return;
        }

        if (_lines.All(l => l.OutstandingQty == 0))
        {
            throw new InvalidOperationException($"오더 {OrderNo}에 할당된 수량이 없어 시작할 수 없습니다.");
        }

        SetStatus(OrderStatus.InProgress);
    }

    /// <summary>파렛트 1개의 작업 완료를 반영한다.</summary>
    public void CompletePallet(int lineNo)
    {
        if (Status != OrderStatus.InProgress)
        {
            throw new InvalidStateTransitionException($"오더 {OrderNo}", Status, OrderStatus.Completed);
        }

        GetLine(lineNo).Complete();
        SettleIfNothingOutstanding();
    }

    /// <summary>작업 취소로 파렛트 1개의 할당을 되돌린다.</summary>
    public void ReleasePallet(int lineNo)
    {
        if (Status is not (OrderStatus.Allocated or OrderStatus.PartiallyAllocated or OrderStatus.InProgress))
        {
            throw new InvalidStateTransitionException($"오더 {OrderNo}", Status, OrderStatus.PartiallyAllocated);
        }

        GetLine(lineNo).Release();
        if (Status == OrderStatus.InProgress)
        {
            SettleIfNothingOutstanding();
        }
        else
        {
            SetStatus(OrderStatus.PartiallyAllocated);
            CancelIfRequested();
        }
    }

    /// <summary>
    /// 오더 취소를 요청한다. 남은 작업이 없으면 바로 취소되고, 있으면 마지막 작업이 취소되거나 끝날 때 취소된다.
    /// </summary>
    public void RequestCancel()
    {
        if (Status is OrderStatus.Completed or OrderStatus.Cancelled)
        {
            throw new InvalidStateTransitionException($"오더 {OrderNo}", Status, OrderStatus.Cancelled);
        }

        CancelRequested = true;
        CancelIfRequested();
    }

    /// <summary>오더를 취소한다. 남아 있는 작업을 먼저 취소해 할당을 모두 해제해야 한다.</summary>
    public void Cancel()
    {
        if (_lines.Any(l => l.OutstandingQty > 0))
        {
            throw new InvalidOperationException($"오더 {OrderNo}에 취소되지 않은 작업이 남아 있습니다.");
        }

        SetStatus(OrderStatus.Cancelled);
    }

    private void SettleIfNothingOutstanding()
    {
        if (_lines.All(l => l.OutstandingQty == 0))
        {
            SetStatus(ShortageQty == 0 ? OrderStatus.Completed : OrderStatus.PartiallyAllocated);
            CancelIfRequested();
        }
    }

    private void CancelIfRequested()
    {
        if (CancelRequested && Status != OrderStatus.Completed && _lines.All(l => l.OutstandingQty == 0))
        {
            Cancel();
        }
    }

    private WorkOrderLine GetLine(int lineNo) =>
        _lines.SingleOrDefault(l => l.LineNo == lineNo)
        ?? throw new ArgumentException($"오더 {OrderNo}에 {lineNo}번 행이 없습니다.", nameof(lineNo));

    private void SetStatus(OrderStatus next)
    {
        // 재할당이나 취소 후에도 여전히 부족하면 같은 상태에 머문다.
        if (Status != next || next == OrderStatus.Cancelled)
        {
            Status = Transitions.Move($"오더 {OrderNo}", Status, next);
        }
    }
}
