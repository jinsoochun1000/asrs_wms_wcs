namespace AsrsDemo.Domain.Cranes;

/// <summary>크레인의 칸·층 좌표. 이동 중에는 소수 값이 된다.</summary>
public readonly record struct CranePosition(double Bay, double Level)
{
    /// <summary>입고대·출고대 앞. 1칸보다 한 칸 앞, 1층 높이다.</summary>
    public static CranePosition Station { get; } = new(0, 1);
}
