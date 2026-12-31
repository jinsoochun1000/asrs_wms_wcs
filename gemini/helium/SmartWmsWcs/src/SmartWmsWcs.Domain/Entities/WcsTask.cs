using SmartWmsWcs.Domain.Enums;

namespace SmartWmsWcs.Domain.Entities;

/// <summary>
/// TB_WCS_TASK - 크레인 제어 작업 큐 및 상태, 실행 시간, 이동 거리
/// </summary>
public class WcsTask
{
    public string TaskId { get; set; } = string.Empty;
    public string OrderId { get; set; } = string.Empty;
    public int Aisle { get; set; }
    public WcsTaskType TaskType { get; set; }
    public WcsTaskStatus Status { get; set; } = WcsTaskStatus.Queued;

    public string SkuCode { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public string? LotNo { get; set; }
    public DateTime? ExpiryDate { get; set; }

    public string SourceLocationId { get; set; } = string.Empty;
    public double SourceBay { get; set; }
    public double SourceLevel { get; set; }

    public string DestLocationId { get; set; } = string.Empty;
    public double DestBay { get; set; }
    public double DestLevel { get; set; }

    public int Priority { get; set; } = 5;
    public bool IsDualCommandPair { get; set; }
    public SchedulingPolicyType SchedulingPolicy { get; set; } = SchedulingPolicyType.DualCommand;
    public PutawayPolicyType PutawayPolicy { get; set; } = PutawayPolicyType.AbcClass;
    public PickingPolicyType PickingPolicy { get; set; } = PickingPolicyType.Fefo;

    public double LoadedTravelDistanceM { get; set; }
    public double EmptyTravelDistanceM { get; set; }
    public double TotalTravelDistanceM => LoadedTravelDistanceM + EmptyTravelDistanceM;
    public double ExecutionSeconds { get; set; }

    public ExceptionScenarioType ExceptionType { get; set; } = ExceptionScenarioType.None;
    public string? ErrorMessage { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}
