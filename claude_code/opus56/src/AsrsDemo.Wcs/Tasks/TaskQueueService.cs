using AsrsDemo.Contracts.Messages;
using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Wcs.Dispatching;
using AsrsDemo.Wcs.Interfacing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.Wcs.Tasks;

/// <param name="EffectivePriority">대기시간을 더한 우선순위. 클수록 먼저 실행한다. 대기 중이 아니면 null.</param>
public sealed record TaskQueueRow(
    int CraneNo,
    string TaskNo,
    WorkTaskType TaskType,
    WorkTaskStatus Status,
    int Priority,
    double? EffectivePriority,
    string Lpn,
    string FromPos,
    string ToPos,
    string? OrderNo,
    DateTime CreatedAt,
    DateTime? StartedAt)
{
    /// <summary>대기 중인 작업만 순서를 바꾸거나 취소할 수 있다.</summary>
    public bool IsWaiting => Status == WorkTaskStatus.Queued;
}

/// <summary>WCS가 접수한 작업의 조회, 우선순위 변경, 취소.</summary>
public sealed class TaskQueueService(
    IDbContextFactory<AsrsDbContext> contextFactory, ISimulationClock clock, ILogger<TaskQueueService> logger)
{
    /// <summary>끝나지 않은 작업을 크레인별로 실행 중, 오류, 대기(실행할 순서) 순으로 돌려준다.</summary>
    /// <param name="craneNo">null이면 모든 크레인.</param>
    public async Task<IReadOnlyList<TaskQueueRow>> GetActiveAsync(int? craneNo, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var tasks = await db.WorkTasks.AsNoTracking()
            .Where(t => (t.Status == WorkTaskStatus.Queued || t.Status == WorkTaskStatus.Executing || t.Status == WorkTaskStatus.Error)
                && (craneNo == null || t.CraneNo == craneNo))
            .ToListAsync(ct);
        var now = clock.UtcNow;
        return
        [
            .. tasks
                .OrderBy(t => t.CraneNo)
                .ThenBy(t => t.Status switch { WorkTaskStatus.Executing => 0, WorkTaskStatus.Error => 1, _ => 2 })
                .ThenByDescending(t => PriorityDispatchPolicy.GetEffectivePriority(t, now))
                .ThenBy(t => t.CreatedAt)
                .ThenBy(t => t.TaskNo, StringComparer.Ordinal)
                .Select(t => new TaskQueueRow(
                    t.CraneNo, t.TaskNo, t.TaskType, t.Status, t.Priority,
                    // 화면에 보이는 자릿수까지만 남겨, 값이 그대로인데도 목록이 계속 바뀌지 않게 한다.
                    t.Status == WorkTaskStatus.Queued ? Math.Round(PriorityDispatchPolicy.GetEffectivePriority(t, now), 1) : null,
                    t.Lpn, t.FromPos, t.ToPos, t.OrderNo, t.CreatedAt, t.StartedAt)),
        ];
    }

    public async Task ChangePriorityAsync(string taskNo, int priority, CancellationToken ct = default)
    {
        if (priority is < WorkOrder.MinPriority or > WorkOrder.MaxPriority)
        {
            throw new BusinessRuleException($"우선순위는 {WorkOrder.MinPriority}~{WorkOrder.MaxPriority}여야 합니다.");
        }

        await ChangeWaitingAsync(taskNo, (_, task) => task.ChangePriority(priority), ct);
        logger.LogInformation("작업 우선순위 변경: {TaskNo} → {Priority}", taskNo, priority);
    }

    /// <summary>대기 중인 작업을 취소하고 WMS에 알린다. 셀과 재고 예약은 WMS가 푼다.</summary>
    public async Task CancelAsync(string taskNo, CancellationToken ct = default)
    {
        await ChangeWaitingAsync(
            taskNo,
            (db, task) =>
            {
                task.Cancel();
                db.SendToWms(
                    InterfaceMessageType.TaskCancelled, taskNo,
                    new TaskReportPayload(clock.UtcNow, Reason: "작업자가 작업 큐에서 취소"), clock.UtcNow);
            },
            ct);
        logger.LogInformation("작업 큐에서 취소: {TaskNo}", taskNo);
    }

    private async Task ChangeWaitingAsync(string taskNo, Action<AsrsDbContext, WorkTask> change, CancellationToken ct)
    {
        // 크레인이 같은 작업을 시작하는 순간과 겹치지 않도록 쓰기 트랜잭션 안에서 상태를 확인한다.
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var task = await db.WorkTasks.SingleOrDefaultAsync(t => t.TaskNo == taskNo, ct);
        if (task is not { Status: WorkTaskStatus.Queued })
        {
            throw new BusinessRuleException($"작업 {taskNo}은(는) 이미 시작됐거나 끝나서 바꿀 수 없습니다.");
        }

        if (await db.HasPendingReassignAsync(taskNo))
        {
            throw new BusinessRuleException($"작업 {taskNo}은(는) 다른 동으로 재할당하는 중입니다. 잠시 뒤 다시 시도하세요.");
        }

        change(db, task);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
