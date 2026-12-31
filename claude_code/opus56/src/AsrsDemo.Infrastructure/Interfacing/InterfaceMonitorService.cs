using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.Infrastructure.Interfacing;

public enum InterfaceDirection
{
    WmsToWcs,
    WcsToWms,
}

public sealed record InterfaceMessageRow(
    InterfaceDirection Direction,
    long Seq,
    Guid MessageId,
    InterfaceMessageType MessageType,
    string TaskNo,
    string Payload,
    InterfaceMessageStatus Status,
    int RetryCount,
    string? ErrorMessage,
    DateTime CreatedAt,
    DateTime? ProcessedAt);

public sealed class InterfaceMonitorService(IDbContextFactory<AsrsDbContext> contextFactory, ILogger<InterfaceMonitorService> logger)
{
    /// <summary>방향별로 보여주는 최대 건수.</summary>
    public const int MaxRowsPerDirection = 500;

    /// <summary>최근 메시지를 새것부터 돌려준다.</summary>
    /// <param name="status">null이면 모든 상태.</param>
    public async Task<IReadOnlyList<InterfaceMessageRow>> GetRecentAsync(
        InterfaceMessageStatus? status, string? taskNo, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var sent = await LoadAsync<WmsToWcsMessage>(db, InterfaceDirection.WmsToWcs, status, taskNo, ct);
        var received = await LoadAsync<WcsToWmsMessage>(db, InterfaceDirection.WcsToWms, status, taskNo, ct);
        return [.. sent.Concat(received).OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Direction).ThenByDescending(m => m.Seq)];
    }

    /// <summary>오류 메시지를 다시 처리 대기로 돌린다.</summary>
    public async Task RetryAsync(InterfaceDirection direction, long seq, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        InterfaceMessage message = direction == InterfaceDirection.WmsToWcs
            ? await db.WmsToWcsMessages.SingleAsync(m => m.Seq == seq, ct)
            : await db.WcsToWmsMessages.SingleAsync(m => m.Seq == seq, ct);
        if (message.Status != InterfaceMessageStatus.Error)
        {
            throw new BusinessRuleException("오류 상태인 메시지만 재처리할 수 있습니다.");
        }

        message.Requeue();
        await db.SaveChangesAsync(ct);
        logger.LogInformation("인터페이스 메시지 재처리 요청: {Direction} {Seq}", direction, seq);
    }

    private static async Task<List<InterfaceMessageRow>> LoadAsync<TMessage>(
        AsrsDbContext db, InterfaceDirection direction, InterfaceMessageStatus? status, string? taskNo, CancellationToken ct)
        where TMessage : InterfaceMessage
    {
        var query = db.Set<TMessage>().AsNoTracking();
        if (status is { } value)
        {
            query = query.Where(m => m.Status == value);
        }

        if (!string.IsNullOrWhiteSpace(taskNo))
        {
            // 작업번호는 모두 대문자다.
            var text = taskNo.Trim().ToUpperInvariant();
            query = query.Where(m => m.TaskNo.Contains(text));
        }

        return await query
            .OrderByDescending(m => m.Seq)
            .Take(MaxRowsPerDirection)
            .Select(m => new InterfaceMessageRow(
                direction, m.Seq, m.MessageId, m.MessageType, m.TaskNo, m.Payload,
                m.Status, m.RetryCount, m.ErrorMessage, m.CreatedAt, m.ProcessedAt))
            .ToListAsync(ct);
    }
}
