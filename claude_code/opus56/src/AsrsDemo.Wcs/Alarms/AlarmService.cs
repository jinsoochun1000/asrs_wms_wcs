using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Contracts.Messages;
using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Domain.Alarms;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Wcs.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.Wcs.Alarms;

public sealed record AlarmRow(
    long Id, string Code, string Name, AlarmSeverity Severity, AlarmStatus Status, int? CraneNo, string? TaskNo,
    DateTime OccurredAt, DateTime? AckAt, DateTime? ClearedAt, string? ActionNote, string Guide);

/// <summary>작업자가 어떻게 할지 골라야 하는 멈춘 작업.</summary>
/// <param name="IsLoaded">화물이 크레인에 실려 있으면 true.</param>
public sealed record StoppedTaskRow(
    int CraneNo, string TaskNo, WorkTaskType TaskType, string Lpn, string FromPos, string ToPos, bool IsLoaded, string Reason);

/// <param name="Unacknowledged">확인하지 않은 알람 수.</param>
/// <param name="StoppedTasks">조치를 기다리는 작업 수.</param>
public sealed record AlarmSummary(int Unacknowledged, int StoppedTasks);

public interface IAlarmMonitor
{
    Task<AlarmSummary> GetSummaryAsync(CancellationToken ct = default);
}

/// <summary>알람의 조회, 확인(Ack), 해제(Cleared).</summary>
public sealed class AlarmService(
    IDbContextFactory<AsrsDbContext> contextFactory,
    IReadOnlyList<ICraneDriver> cranes,
    ICraneOperations operations,
    ISimulationClock clock,
    ILogger<AlarmService> logger) : IAlarmMonitor
{
    /// <summary>이력에 보여주는 최근 알람 수.</summary>
    public const int MaxRows = 300;

    public async Task<AlarmSummary> GetSummaryAsync(CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        return new AlarmSummary(
            await db.Alarms.CountAsync(a => a.Status == AlarmStatus.Raised, ct),
            await db.WorkTasks.CountAsync(t => t.Status == WorkTaskStatus.Error, ct));
    }

    /// <summary>최근 알람부터 돌려준다.</summary>
    /// <param name="openOnly">해제된 알람을 제외한다.</param>
    public async Task<IReadOnlyList<AlarmRow>> GetAlarmsAsync(bool openOnly, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var alarms = await db.Alarms.AsNoTracking()
            .Where(a => !openOnly || a.Status != AlarmStatus.Cleared)
            .OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.Id)
            .Take(MaxRows)
            .ToListAsync(ct);
        return
        [
            .. alarms.Select(a =>
            {
                var definition = AlarmCatalog.Get(a.Code);
                return new AlarmRow(
                    a.Id, a.Code, definition.Name, a.Severity, a.Status, a.CraneNo, a.TaskNo,
                    a.OccurredAt, a.AckAt, a.ClearedAt, a.ActionNote, definition.Guide);
            }),
        ];
    }

    public async Task<IReadOnlyList<StoppedTaskRow>> GetStoppedTasksAsync(CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var stopped = await (
            from task in db.WorkTasks.AsNoTracking()
            where task.Status == WorkTaskStatus.Error
            join crane in db.Cranes on task.CraneNo equals crane.CraneNo
            orderby task.CraneNo, task.TaskNo
            select new { Task = task, crane.LoadedLpn }).ToListAsync(ct);
        var taskNos = stopped.ConvertAll(x => x.Task.TaskNo);
        var failures = await db.WcsToWmsMessages.AsNoTracking()
            .Where(m => m.MessageType == InterfaceMessageType.TaskFailed && taskNos.Contains(m.TaskNo))
            .OrderBy(m => m.Seq)
            .ToListAsync(ct);
        return
        [
            .. stopped.Select(x => new StoppedTaskRow(
                x.Task.CraneNo, x.Task.TaskNo, x.Task.TaskType, x.Task.Lpn, x.Task.FromPos, x.Task.ToPos,
                x.LoadedLpn == x.Task.Lpn, Describe(failures.Last(m => m.TaskNo == x.Task.TaskNo)))),
        ];
    }

    public async Task AcknowledgeAsync(long id, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var alarm = await FindAsync(db, id, ct);
        if (alarm.Status != AlarmStatus.Raised)
        {
            throw new BusinessRuleException("이미 확인한 알람입니다.");
        }

        alarm.Acknowledge(clock.UtcNow);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        logger.LogInformation("알람 확인: {Code} {CraneNo}호기", alarm.Code, alarm.CraneNo);
    }

    /// <summary>원인이 사라진 알람을 해제한다.</summary>
    /// <param name="note">작업자가 입력한 조치 내용. 자동으로 기록된 내용이 있으면 비워도 된다.</param>
    public async Task ClearAsync(long id, string note, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var alarm = await FindAsync(db, id, ct);
        if (alarm.Status != AlarmStatus.Acknowledged)
        {
            throw new BusinessRuleException(alarm.Status == AlarmStatus.Raised ? "먼저 알람을 확인하세요." : "이미 해제한 알람입니다.");
        }

        if (await GetRemainingProblemAsync(db, alarm, ct) is { } problem)
        {
            throw new BusinessRuleException($"아직 해제할 수 없습니다. {problem}");
        }

        if (!string.IsNullOrWhiteSpace(note))
        {
            alarm.RecordAction(note.Trim());
        }
        else if (alarm.ActionNote is null)
        {
            throw new BusinessRuleException("조치 내용을 입력하세요.");
        }

        alarm.Clear(clock.UtcNow);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        logger.LogInformation("알람 해제: {Code} {CraneNo}호기, {Note}", alarm.Code, alarm.CraneNo, alarm.ActionNote);
    }

    private async Task<string?> GetRemainingProblemAsync(AsrsDbContext db, Alarm alarm, CancellationToken ct)
    {
        if (alarm.TaskNo is { } taskNo
            && await db.WorkTasks.AnyAsync(t => t.TaskNo == taskNo && t.Status == WorkTaskStatus.Error, ct))
        {
            return $"작업 {taskNo}을(를) 어떻게 할지 먼저 고르세요.";
        }

        return alarm.Code switch
        {
            CraneAlarmCodes.ForkTimeout when GetState(alarm.CraneNo!.Value) == CraneState.Fault => "크레인을 먼저 리셋하세요.",
            CraneAlarmCodes.LinkLost when operations.GetActivity(alarm.CraneNo!.Value).IsOffline => "아직 통신이 복구되지 않았습니다.",
            CraneAlarmCodes.EmergencyStop when operations.IsEmergencyStopped => "비상정지를 먼저 해제하세요.",
            CraneAlarmCodes.EmergencyStop when cranes.Any(c => c.GetStatus().State == CraneState.EStop) => "크레인을 먼저 리셋하세요.",
            _ => null,
        };
    }

    private CraneState GetState(int craneNo) => cranes.Single(c => c.CraneNo == craneNo).GetStatus().State;

    private static string Describe(WcsToWmsMessage failure)
    {
        var report = failure.ReadPayload<TaskReportPayload>();
        return report.AlarmCode is { } code ? $"{code} {AlarmCatalog.Get(code).Name}" : report.Reason ?? "";
    }

    private static async Task<Alarm> FindAsync(AsrsDbContext db, long id, CancellationToken ct) =>
        await db.Alarms.SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw new BusinessRuleException("알람을 찾을 수 없습니다.");
}
