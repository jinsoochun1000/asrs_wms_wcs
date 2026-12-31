namespace AsrsDemo.Domain.Warehouse;

/// <summary>작업의 출발·도착 위치로 쓰는 입고대·출고대 코드.</summary>
public static class StationCode
{
    public static string Inbound(int aisle) => $"{aisle:00}-IN";

    public static string Outbound(int aisle) => $"{aisle:00}-OUT";

    public static bool IsStation(string position) =>
        position.EndsWith("-IN", StringComparison.Ordinal) || position.EndsWith("-OUT", StringComparison.Ordinal);
}
