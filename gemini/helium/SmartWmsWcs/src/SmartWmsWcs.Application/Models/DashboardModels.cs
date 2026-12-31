using SmartWmsWcs.Domain.Enums;

namespace SmartWmsWcs.Application.Models;

public sealed class DashboardKpi
{
    public int TotalCells { get; init; }
    public int OccupiedCells { get; init; }
    public int ReservedCells { get; init; }
    public int BlockedCells { get; init; }
    public double OccupancyRatePercent => TotalCells == 0 ? 0 : (OccupiedCells * 100.0) / TotalCells;
    public int PendingOrders { get; init; }
    public int QueuedTasks { get; init; }
    public int CompletedTasks { get; init; }
    public double ThroughputPerHour { get; init; }
    public double AverageTaskSeconds { get; init; }
    public int AlarmCount { get; init; }
    public double SimulationElapsedSeconds { get; init; }
}

public sealed class PolicyMetricsBucket
{
    public string PolicyName { get; init; } = string.Empty;
    public int CompletedCount { get; set; }
    public double TotalExecutionSeconds { get; set; }
    public double TotalTravelDistanceM { get; set; }
    public double EmptyTravelDistanceM { get; set; }
    public int DualCommandChainedCount { get; set; }

    public double AvgExecutionSeconds => CompletedCount == 0 ? 0 : TotalExecutionSeconds / CompletedCount;
    public double AvgTotalDistanceM => CompletedCount == 0 ? 0 : TotalTravelDistanceM / CompletedCount;
    public double AvgEmptyDistanceM => CompletedCount == 0 ? 0 : EmptyTravelDistanceM / CompletedCount;
    public double EmptyRatioPercent => TotalTravelDistanceM <= 0.001 ? 0 : (EmptyTravelDistanceM / TotalTravelDistanceM) * 100.0;
}

public sealed class AisleBalanceInfo
{
    public int Aisle { get; init; }
    public int TotalCells { get; init; }
    public int OccupiedCells { get; init; }
    public int ReservedInCells { get; init; }
    public double OccupancyPercent => TotalCells == 0 ? 0 : ((OccupiedCells + ReservedInCells) * 100.0) / TotalCells;
}

public sealed class OccupancyPoint
{
    public double ElapsedSeconds { get; init; }
    public double OccupancyPercent { get; init; }
}

public sealed class AlgorithmComparisonStats
{
    public PolicyMetricsBucket SingleCommand { get; init; } = new() { PolicyName = "Single Command (SC)" };
    public PolicyMetricsBucket DualCommand { get; init; } = new() { PolicyName = "Dual Command (DC)" };
    public PolicyMetricsBucket Aging { get; init; } = new() { PolicyName = "Aging (기아방지)" };
    public List<AisleBalanceInfo> AisleBalances { get; init; } = [];
    public List<OccupancyPoint> OccupancyHistory { get; init; } = [];
}

public sealed class CellRenderInfo
{
    public string LocationId { get; init; } = string.Empty;
    public int Aisle { get; init; }
    public LocationSide Side { get; init; }
    public int Bay { get; init; }
    public int Level { get; init; }
    public int Depth { get; init; }
    public LocationStatus Status { get; init; }
    public string? SkuCode { get; init; }
    public string? ItemName { get; init; }
    public AbcClass? AbcClass { get; init; }
    public int Quantity { get; init; }
    public string? LotNo { get; init; }
    public DateTime? InboundDate { get; init; }
    public DateTime? ExpiryDate { get; init; }
    public double WeightKg { get; init; }
    public string? Note { get; init; }
}

public sealed class InventoryRowDto
{
    public long InventoryId { get; init; }
    public string LocationId { get; init; } = string.Empty;
    public int Aisle { get; init; }
    public string SkuCode { get; init; } = string.Empty;
    public string ItemName { get; init; } = string.Empty;
    public AbcClass AbcClass { get; init; }
    public int Quantity { get; init; }
    public string LotNo { get; init; } = string.Empty;
    public DateTime InboundDate { get; init; }
    public DateTime ExpiryDate { get; init; }
    public double WeightKg { get; init; }
}

public sealed class CraneSnapshot
{
    public string CraneId { get; init; } = string.Empty;
    public int Aisle { get; init; }
    public CraneState State { get; init; }
    public double CurrentBay { get; init; }
    public double CurrentLevel { get; init; }
    public double TargetBay { get; init; }
    public double TargetLevel { get; init; }
    public bool HasLoad { get; init; }
    public string? CarryingSkuCode { get; init; }
    public string? ActiveTaskId { get; init; }
    public bool IsManualFault { get; init; }
    public string? AlarmMessage { get; init; }
    public double UtilizationPercent { get; init; }
    public double CumulativeTravelDistanceM { get; init; }
    public double CumulativeEmptyDistanceM { get; init; }
    public int CompletedTaskCount { get; init; }
}

public sealed class SimulationSnapshot
{
    public DashboardKpi Kpi { get; init; } = new();
    public List<CraneSnapshot> Cranes { get; init; } = [];
    public List<CellRenderInfo> Cells { get; init; } = [];
    public AlgorithmComparisonStats Comparison { get; init; } = new();
}
