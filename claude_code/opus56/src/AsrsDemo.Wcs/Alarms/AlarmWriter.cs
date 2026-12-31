using AsrsDemo.Domain.Alarms;
using AsrsDemo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AsrsDemo.Wcs.Alarms;

/// <summary>알람을 기록한다. 저장은 하지 않으므로 업무 데이터와 함께 한 트랜잭션으로 저장된다.</summary>
internal static class AlarmWriter
{
    /// <param name="craneNo">모든 크레인에 해당하면 null.</param>
    public static void RaiseAlarm(this AsrsDbContext db, string code, int? craneNo, string? taskNo, DateTime now) =>
        db.Add(new Alarm(code, craneNo, taskNo, AlarmCatalog.Get(code).Severity, now));

    /// <summary>작업의 해제되지 않은 알람에 조치 내용을 덧붙인다.</summary>
    public static async Task RecordTaskActionAsync(this AsrsDbContext db, string taskNo, string note)
    {
        foreach (var alarm in await db.Alarms.Where(a => a.TaskNo == taskNo && a.Status != AlarmStatus.Cleared).ToListAsync())
        {
            alarm.RecordAction(note);
        }
    }

    public static async Task RecordActionAsync(this AsrsDbContext db, string code, int? craneNo, string note)
    {
        foreach (var alarm in await db.Alarms
            .Where(a => a.Code == code && a.CraneNo == craneNo && a.Status != AlarmStatus.Cleared).ToListAsync())
        {
            alarm.RecordAction(note);
        }
    }
}
