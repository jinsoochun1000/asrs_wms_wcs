namespace AsrsDemo.Domain.Warehouse;

public enum LocationStatus
{
    /// <summary>공셀.</summary>
    Empty,

    /// <summary>입고예약.</summary>
    InReserved,

    /// <summary>적재.</summary>
    Occupied,

    /// <summary>출고예약.</summary>
    OutReserved,
}
