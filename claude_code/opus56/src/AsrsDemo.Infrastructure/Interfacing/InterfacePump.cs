using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.Infrastructure.Interfacing;

/// <summary>한 방향의 메시지를 받아 업무 처리를 하는 쪽. WMS와 WCS가 각각 구현한다.</summary>
public interface IInterfaceHandler<in TMessage>
    where TMessage : InterfaceMessage
{
    /// <summary>변경 내용을 <paramref name="db"/>에 반영만 한다. 저장과 커밋은 호출한 쪽이 한다.</summary>
    Task HandleAsync(AsrsDbContext db, TMessage message, CancellationToken ct);
}

public interface IInterfacePump
{
    /// <summary>처리할 수 있는 메시지를 순서대로 모두 처리한다.</summary>
    Task ProcessPendingAsync(CancellationToken ct);
}

/// <summary>
/// 인터페이스 테이블을 읽어 처리한다. 업무 변경과 처리 완료 표시를 한 트랜잭션으로 저장하므로
/// 같은 메시지가 두 번 반영되지 않는다.
/// </summary>
public sealed class InterfacePump<TMessage>(
    IDbContextFactory<AsrsDbContext> contextFactory,
    IInterfaceHandler<TMessage> handler,
    ISimulationClock clock,
    ILogger<InterfacePump<TMessage>> logger) : IInterfacePump
    where TMessage : InterfaceMessage
{
    public async Task ProcessPendingAsync(CancellationToken ct)
    {
        List<(long Seq, string TaskNo, InterfaceMessageStatus Status)> pending;
        await using (var db = await contextFactory.CreateDbContextAsync(ct))
        {
            pending = (await db.Set<TMessage>().AsNoTracking()
                // "처리됨이 아님"으로 찾으면 인덱스를 쓰지 못해, 쌓인 메시지를 매초 모두 훑게 된다.
                .Where(m => m.Status == InterfaceMessageStatus.New || m.Status == InterfaceMessageStatus.Error)
                .OrderBy(m => m.Seq)
                .Select(m => new { m.Seq, m.TaskNo, m.Status })
                .ToListAsync(ct))
                .ConvertAll(m => (m.Seq, m.TaskNo, m.Status));
        }

        // 앞선 메시지가 처리되지 않은 작업은 뒤 메시지도 미뤄 순서가 뒤바뀌지 않게 한다.
        var blockedTasks = new HashSet<string>();
        foreach (var (seq, taskNo, status) in pending)
        {
            if (blockedTasks.Contains(taskNo))
            {
                continue;
            }

            if (status == InterfaceMessageStatus.Error || !await ProcessAsync(seq, ct))
            {
                blockedTasks.Add(taskNo);
            }
        }
    }

    /// <returns>처리됐거나 이미 처리된 메시지면 true.</returns>
    public async Task<bool> ProcessAsync(long seq, CancellationToken ct)
    {
        try
        {
            await using var db = await contextFactory.CreateDbContextAsync(ct);
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var message = await db.Set<TMessage>().SingleAsync(m => m.Seq == seq, ct);
            if (message.Status != InterfaceMessageStatus.New)
            {
                return message.Status == InterfaceMessageStatus.Processed;
            }

            await handler.HandleAsync(db, message, ct);
            message.MarkProcessed(clock.UtcNow);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "인터페이스 메시지 처리 실패: {Table} {Seq}", typeof(TMessage).Name, seq);
            await RecordFailureAsync(seq, ex, ct);
            return false;
        }
    }

    private async Task RecordFailureAsync(long seq, Exception error, CancellationToken ct)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var message = await db.Set<TMessage>().SingleAsync(m => m.Seq == seq, ct);
        message.RecordFailure(error.GetBaseException().Message);
        await db.SaveChangesAsync(ct);
    }
}
