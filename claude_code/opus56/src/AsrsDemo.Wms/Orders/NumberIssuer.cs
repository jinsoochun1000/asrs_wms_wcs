using System.Globalization;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AsrsDemo.Wms.Orders;

/// <summary>오더·작업·LPN 번호를 이어서 매긴다. 쓰기 트랜잭션 안에서 만들어야 번호가 겹치지 않는다.</summary>
internal sealed class NumberIssuer
{
    private readonly string _taskPrefix;
    private int _lastTask;
    private int _lastLpn;

    private NumberIssuer(string taskPrefix, int lastTask, int lastLpn)
    {
        _taskPrefix = taskPrefix;
        _lastTask = lastTask;
        _lastLpn = lastLpn;
    }

    /// <param name="localDate">번호에 넣을 날짜. 작업자가 보는 현지 날짜다.</param>
    public static async Task<NumberIssuer> CreateAsync(AsrsDbContext db, DateTime localDate, CancellationToken ct)
    {
        var taskPrefix = $"T-{FormatDate(localDate)}-";
        return new NumberIssuer(
            taskPrefix,
            await GetLastAsync(db.WorkTasks.Select(t => t.TaskNo), taskPrefix, ct),
            await GetLastAsync(db.Pallets.Select(p => p.Lpn), "P", ct));
    }

    public static async Task<string> NextOrderNoAsync(AsrsDbContext db, OrderType type, DateTime localDate, CancellationToken ct)
    {
        var prefix = $"{(type == OrderType.Inbound ? "IN" : "OUT")}-{FormatDate(localDate)}-";
        return $"{prefix}{await GetLastAsync(db.WorkOrders.Select(o => o.OrderNo), prefix, ct) + 1:0000}";
    }

    public string NextTaskNo() => $"{_taskPrefix}{++_lastTask:00000}";

    public string NextLpn() => $"P{++_lastLpn:00000000}";

    // 자릿수가 늘어나도 순서가 맞도록 길이부터 비교한다.
    private static async Task<int> GetLastAsync(IQueryable<string> numbers, string prefix, CancellationToken ct)
    {
        var last = await numbers
            .Where(n => n.StartsWith(prefix))
            .OrderByDescending(n => n.Length).ThenByDescending(n => n)
            .FirstOrDefaultAsync(ct);
        return last is null ? 0 : int.Parse(last.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture);
    }

    private static string FormatDate(DateTime date) => date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
}
