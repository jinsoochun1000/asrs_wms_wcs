using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AsrsDemo.Wcs.Interfacing;

/// <summary>작업을 바꾸기 전에, 아직 처리되지 않은 메시지와 어긋나지 않는지 확인한다.</summary>
internal static class PendingMessages
{
    /// <summary>WMS가 이미 경로를 바꿨지만 작업에는 아직 반영되지 않았으면 true. 옛 경로로 시작하거나 취소하면 안 된다.</summary>
    public static Task<bool> HasPendingReassignAsync(this AsrsDbContext db, string taskNo) =>
        db.WmsToWcsMessages.AnyAsync(m =>
            m.TaskNo == taskNo && m.MessageType == InterfaceMessageType.TaskReassign && m.Status != InterfaceMessageStatus.Processed);

    /// <returns>작업에 대해 처리되지 않은 양방향 메시지의 상태.</returns>
    public static async Task<List<InterfaceMessageStatus>> GetPendingStatusesAsync(this AsrsDbContext db, string taskNo) =>
    [
        .. await db.WmsToWcsMessages
            .Where(m => m.TaskNo == taskNo && m.Status != InterfaceMessageStatus.Processed).Select(m => m.Status).ToListAsync(),
        .. await db.WcsToWmsMessages
            .Where(m => m.TaskNo == taskNo && m.Status != InterfaceMessageStatus.Processed).Select(m => m.Status).ToListAsync(),
    ];
}
