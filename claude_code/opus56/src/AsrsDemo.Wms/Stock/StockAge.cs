namespace AsrsDemo.Wms.Stock;

public static class StockAge
{
    public static int GetDays(DateTime inboundAt, DateTime now) => Math.Max(0, (int)(now - inboundAt).TotalDays);

    public static bool IsExpired(DateTime? expireDate, DateTime now) => expireDate <= now;
}
