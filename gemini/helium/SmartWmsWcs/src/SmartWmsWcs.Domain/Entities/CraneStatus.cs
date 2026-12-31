using SmartWmsWcs.Domain.Enums;

namespace SmartWmsWcs.Domain.Entities;

/// <summary>
/// TB_CRANE_STATUS - 크레인 실시간 상태 및 파라미터
/// </summary>
public class CraneStatus
{
    public string CraneId { get; set; } = string.Empty; // SC-01, SC-02, SC-03
    public int Aisle { get; set; }
    public CraneState State { get; set; } = CraneState.Idle;
    public double CurrentBay { get; set; } = 0.0;
    public double CurrentLevel { get; set; } = 1.0;
    public double TargetBay { get; set; } = 0.0;
    public double TargetLevel { get; set; } = 1.0;
    public bool HasLoad { get; set; }
    public string? CarryingSkuCode { get; set; }
    public string? ActiveTaskId { get; set; }
    public bool IsManualFault { get; set; }
    public string? AlarmMessage { get; set; }

    public double SpeedX { get; set; } = 3.2; // m/s
    public double SpeedY { get; set; } = 1.2; // m/s
    public double CumulativeTravelDistanceM { get; set; }
    public double CumulativeEmptyDistanceM { get; set; }
    public double ActiveTimeSeconds { get; set; }
    public double TotalElapsedSeconds { get; set; }
    public int CompletedTaskCount { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    public double UtilizationPercent =>
        TotalElapsedSeconds <= 0.001 ? 0.0 : Math.Clamp((ActiveTimeSeconds / TotalElapsedSeconds) * 100.0, 0.0, 100.0);
}
