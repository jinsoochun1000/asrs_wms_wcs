namespace AsrsDemo.Infrastructure.Seeding;

public sealed class DemoDataOptions
{
    public int RandomSeed { get; set; } = 20260101;

    /// <summary>초기 적재율(0~1).</summary>
    public double FillRate { get; set; } = 0.6;

    /// <summary>초기 재고의 기준 시각이자 시뮬레이션 시계의 시작 시각. 실제 날짜와 무관하게 고정해 매번 같은 데이터를 만든다.</summary>
    public DateTimeOffset BaseTime { get; set; } = new(2026, 1, 1, 9, 0, 0, TimeSpan.FromHours(9));

    public IReadOnlyList<string> Validate() =>
        FillRate is >= 0 and <= 1 ? [] : [$"초기 적재율(FillRate)은 0~1 범위여야 합니다. 현재 값: {FillRate}"];
}
