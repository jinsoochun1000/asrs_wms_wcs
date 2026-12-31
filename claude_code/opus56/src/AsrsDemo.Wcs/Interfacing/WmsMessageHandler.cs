using AsrsDemo.Contracts.Messages;
using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Wcs.Alarms;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.Wcs.Interfacing;

/// <summary>WMS가 보낸 작업 지시를 받는다. 전송된 뒤의 작업 상태는 WCS가 관리한다.</summary>
public sealed class WmsMessageHandler(ISimulationClock clock, ILogger<WmsMessageHandler> logger) : IInterfaceHandler<WmsToWcsMessage>
{
    public async Task HandleAsync(AsrsDbContext db, WmsToWcsMessage message, CancellationToken ct)
    {
        var task = await db.WorkTasks.SingleOrDefaultAsync(t => t.TaskNo == message.TaskNo, ct)
            ?? throw new InvalidOperationException($"작업 {message.TaskNo}이(가) 없습니다.");

        switch (message.MessageType)
        {
            case InterfaceMessageType.TaskCreate:
                task.Enqueue();
                Report(db, InterfaceMessageType.TaskAccepted, task.TaskNo);
                break;
            case InterfaceMessageType.TaskCancel:
                await CancelAsync(db, task, message.ReadPayload<TaskCancelPayload>().Reason, ct);
                break;
            case InterfaceMessageType.TaskReassign:
                await ReassignAsync(db, task, message.ReadPayload<TaskReassignPayload>(), ct);
                break;
            default:
                throw new NotSupportedException($"WCS가 처리할 수 없는 메시지입니다: {message.MessageType}");
        }
    }

    /// <summary>바뀐 경로를 반영하고, 이상으로 멈춘 작업이면 이어서 하게 한다.</summary>
    private async Task ReassignAsync(AsrsDbContext db, WorkTask task, TaskReassignPayload next, CancellationToken ct)
    {
        var note = $"{task.FromPos} → {task.ToPos} 작업을 {next.FromPos} → {next.ToPos}(으)로 자동 재할당";
        var isStopped = task.Status == WorkTaskStatus.Error;
        var crane = await db.Cranes.SingleAsync(c => c.CraneNo == task.CraneNo, ct);
        var isLoaded = crane.LoadedLpn == task.Lpn;
        task.Reassign(next.Lpn, next.FromPos, next.ToPos, next.CraneNo);
        if (isStopped && isLoaded)
        {
            task.Start(clock.UtcNow);
        }
        else if (isStopped)
        {
            task.Enqueue();
            crane.ReleaseTask();
        }

        await db.RecordTaskActionAsync(task.TaskNo, note);
        logger.LogInformation("작업 재할당: {TaskNo} {Note}", task.TaskNo, note);
    }

    private async Task CancelAsync(AsrsDbContext db, WorkTask task, string reason, CancellationToken ct)
    {
        switch (task.Status)
        {
            // 화물을 싣지 못하고 멈춘 작업은 WMS가 취소할 수 있다. 실은 뒤에는 작업자가 화물을 치워야 한다.
            case WorkTaskStatus.Error when await db.Cranes.SingleAsync(c => c.CraneNo == task.CraneNo, ct)
                is { LoadedLpn: null } crane && crane.CurrentTaskNo == task.TaskNo:
                task.Cancel();
                crane.ReleaseTask();
                Report(db, InterfaceMessageType.TaskCancelled, task.TaskNo);
                await db.RecordTaskActionAsync(task.TaskNo, $"작업 취소: {reason}");
                logger.LogInformation("작업 취소: {TaskNo} {Reason}", task.TaskNo, reason);
                break;
            case WorkTaskStatus.Sent or WorkTaskStatus.Queued:
                task.Cancel();
                Report(db, InterfaceMessageType.TaskCancelled, task.TaskNo);
                logger.LogInformation("작업 취소: {TaskNo}", task.TaskNo);
                break;
            case WorkTaskStatus.Cancelled:
                // 취소를 두 번 요청한 경우. 이미 알렸으므로 다시 보고하지 않는다.
                break;
            default:
                Report(db, InterfaceMessageType.TaskCancelRejected, task.TaskNo, $"{task.Status} 상태의 작업은 취소할 수 없습니다.");
                break;
        }
    }

    private void Report(AsrsDbContext db, InterfaceMessageType type, string taskNo, string? reason = null) =>
        db.SendToWms(type, taskNo, new TaskReportPayload(clock.UtcNow, Reason: reason), clock.UtcNow);
}
