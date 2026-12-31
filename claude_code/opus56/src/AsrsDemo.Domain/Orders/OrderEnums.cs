namespace AsrsDemo.Domain.Orders;

public enum OrderType
{
    Inbound,
    Outbound,
}

public enum OrderStatus
{
    Created,
    Allocated,

    /// <summary>일부만 할당됨. 재할당하거나 취소할 수 있다.</summary>
    PartiallyAllocated,
    InProgress,
    Completed,
    Cancelled,
}
