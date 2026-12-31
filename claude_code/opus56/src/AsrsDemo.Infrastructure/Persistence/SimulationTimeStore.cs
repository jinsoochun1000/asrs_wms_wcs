using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace AsrsDemo.Infrastructure.Persistence;

/// <summary>DB에 저장된 마지막 시뮬레이션 시각. 다시 시작하면 이 시각부터 이어 간다.</summary>
public static class SimulationTimeStore
{
    public const string Key = "Simulation:CurrentTimeUtc";

    public static string Format(DateTime utc) => utc.ToString("O", CultureInfo.InvariantCulture);

    public static async Task<DateTime> GetSimulationTimeAsync(this AsrsDbContext db, CancellationToken ct)
    {
        var value = await db.SystemSettings.Where(s => s.Key == Key).Select(s => s.Value).SingleAsync(ct);
        var saved = DateTime.ParseExact(value, "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

        // 비정상 종료로 마지막 저장이 늦었더라도 이미 기록된 입출고보다 과거로 돌아가지 않게 한다.
        var lastTransaction = await db.StockTransactions.MaxAsync(t => (DateTime?)t.CreatedAt, ct);
        return lastTransaction > saved ? lastTransaction.Value : saved;
    }

    public static async Task SaveSimulationTimeAsync(this AsrsDbContext db, DateTime utc, CancellationToken ct)
    {
        var value = Format(utc);
        await db.SystemSettings.Where(s => s.Key == Key).ExecuteUpdateAsync(u => u.SetProperty(s => s.Value, value), ct);
    }
}
