using SmartWmsWcs.Domain.Enums;

namespace SmartWmsWcs.Domain.Entities;

/// <summary>
/// TB_LOCATION - 창고 셀 좌표 및 상태
/// 좌표 체계: Aisle-Side-Bay-Level-Depth (예: A01-L-05-03-1)
/// </summary>
public class Location
{
    public string LocationId { get; set; } = string.Empty;
    public int Aisle { get; set; }
    public LocationSide Side { get; set; }
    public int Bay { get; set; }
    public int Level { get; set; }
    public int Depth { get; set; } = 1;
    public LocationStatus Status { get; set; } = LocationStatus.Empty;
    public double MaxWeightKg { get; set; } = 1500.0;
    public string? Note { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    public static string BuildLocationId(int aisle, LocationSide side, int bay, int level, int depth = 1)
        => $"A{aisle:00}-{side}-{bay:00}-{level:00}-{depth}";

    public double DistanceXTo(double targetBay, double bayPitchM)
        => Math.Abs(Bay - targetBay) * bayPitchM;

    public double DistanceYTo(double targetLevel, double levelPitchM)
        => Math.Abs(Level - targetLevel) * levelPitchM;
}
