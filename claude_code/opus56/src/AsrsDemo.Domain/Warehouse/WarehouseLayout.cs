using AsrsDemo.Domain.Items;

namespace AsrsDemo.Domain.Warehouse;

/// <summary>창고 구성(3.1). 값은 설정에서 읽으며 코드 다른 곳에 크기를 고정하지 않는다.</summary>
public sealed class WarehouseLayout
{
    // 로케이션 코드(예: 01-L-05-03-1)가 동·칸·층을 두 자리로 표기한다.
    private const int MaxTwoDigitIndex = 99;

    public int Aisles { get; set; } = 3;
    public int Sides { get; set; } = 1;
    public int Bays { get; set; } = 20;
    public int Levels { get; set; } = 10;
    public int Depths { get; set; } = 1;
    public double BayPitchMeters { get; set; } = 1.4;
    public double LevelPitchMeters { get; set; } = 1.5;
    public int StationBufferCapacity { get; set; } = 3;

    /// <summary>셀 허용 중량(kg).</summary>
    public double CellMaxWeightKg { get; set; } = 1000;

    /// <summary>높이 등급이 High인 위쪽 층 수. 나머지 층은 Low다.</summary>
    public int HighLevelCount { get; set; } = 3;

    public int CellsPerAisle => Sides * Bays * Levels * Depths;

    public int TotalCells => Aisles * CellsPerAisle;

    public HeightClass GetHeightClass(int level) =>
        level > Levels - HighLevelCount ? HeightClass.High : HeightClass.Low;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        CheckRange(errors, "동(Aisles)", Aisles, 1, MaxTwoDigitIndex);
        CheckRange(errors, "랙 면(Sides)", Sides, 1, 2);
        CheckRange(errors, "칸(Bays)", Bays, 1, MaxTwoDigitIndex);
        CheckRange(errors, "층(Levels)", Levels, 1, MaxTwoDigitIndex);

        if (Depths != 1)
        {
            errors.Add($"깊이(Depths)는 1만 허용합니다. 현재 값: {Depths}");
        }

        CheckPositive(errors, "칸 간격(BayPitchMeters)", BayPitchMeters);
        CheckPositive(errors, "층 간격(LevelPitchMeters)", LevelPitchMeters);

        CheckPositive(errors, "셀 허용 중량(CellMaxWeightKg)", CellMaxWeightKg);

        if (HighLevelCount < 0)
        {
            errors.Add($"High 층 수(HighLevelCount)는 0 이상이어야 합니다. 현재 값: {HighLevelCount}");
        }

        if (StationBufferCapacity < 1)
        {
            errors.Add($"입출고대 버퍼(StationBufferCapacity)는 1 이상이어야 합니다. 현재 값: {StationBufferCapacity}");
        }

        return errors;
    }

    private static void CheckRange(List<string> errors, string name, int value, int min, int max)
    {
        if (value < min || value > max)
        {
            errors.Add($"{name}은(는) {min}~{max} 범위여야 합니다. 현재 값: {value}");
        }
    }

    private static void CheckPositive(List<string> errors, string name, double value)
    {
        if (!double.IsFinite(value) || value <= 0)
        {
            errors.Add($"{name}은(는) 0보다 커야 합니다. 현재 값: {value}");
        }
    }
}
