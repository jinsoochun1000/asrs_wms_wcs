using AsrsDemo.Contracts.Messages;
using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.Wms.Orders;

/// <summary>
/// 이상이 난 작업에 다른 셀이나 재고를 배정해 WCS에 알린다(8장). 새 예약과 옛 예약의 해제는 한 트랜잭션이며, 저장은 호출한 쪽이 한다.
/// </summary>
public sealed class TaskReassigner(OrderAllocator allocator, ISimulationClock clock, ILogger<TaskReassigner> logger)
{
    /// <summary>E101 이중입고: 셀을 사용금지로 바꾸고 같은 동의 다른 셀을 배정한다.</summary>
    public async Task HandleDoubleStorageAsync(AsrsDbContext db, WorkTask task, CancellationToken ct)
    {
        var cell = await FindCellAsync(db, task.ToPos, ct);
        cell.Block("E101 이중입고: 장부에 없는 화물이 있음");
        await ChangeDestinationAsync(db, task, ct);
    }

    /// <summary>실은 화물을 넣을 셀을 같은 동에서 다시 고른다. 없으면 옛 예약을 그대로 두고 작업자가 다시 요청하기를 기다린다.</summary>
    public async Task ChangeDestinationAsync(AsrsDbContext db, WorkTask task, CancellationToken ct)
    {
        var session = await allocator.CreateSessionAsync(db, ct);
        var pallet = await FindPalletAsync(db, task.Lpn, ct);
        if (await allocator.SelectCellAsync(session, pallet, task.CraneNo, ct) is not { } next)
        {
            logger.LogWarning("{Aisle}동에 작업 {TaskNo}의 화물을 넣을 다른 셀이 없습니다", task.CraneNo, task.TaskNo);
            return;
        }

        (await FindCellAsync(db, task.ToPos, ct)).CancelInbound();
        next.ReserveInbound();
        Send(db, task, task.Lpn, task.FromPos, next.LocationCode, task.CraneNo);
    }

    /// <summary>E102 공출고, E202 과중량: 꺼낼 수 없는 재고를 보류하고 다른 재고를 배정한다. 없으면 작업을 취소해 부족 수량으로 돌린다.</summary>
    /// <param name="blockReason">셀도 사용금지로 바꿀 때의 사유. 셀에 문제가 없으면 null.</param>
    public async Task ReplaceStockAsync(AsrsDbContext db, WorkTask task, string? blockReason, CancellationToken ct)
    {
        var cell = await FindCellAsync(db, task.FromPos, ct);
        (await FindPalletAsync(db, task.Lpn, ct)).SetHold(true);
        if (blockReason is not null)
        {
            cell.Block(blockReason);
        }

        if (task.TaskType == WorkTaskType.Outbound
            && await FindOrderAsync(db, task, ct) is { CancelRequested: false } order
            && await allocator.SelectStockAsync(
                await allocator.CreateSessionAsync(db, ct, includeCraneNo: task.CraneNo), GetLine(order, task), ct) is { } next)
        {
            cell.CancelOutbound();
            next.Cell.ReserveOutbound();
            Send(db, task, next.Pallet.Lpn, next.Cell.LocationCode, StationCode.Outbound(next.Cell.Aisle), next.Cell.Aisle);
            return;
        }

        Cancel(db, task, "대신할 재고가 없음");
    }

    /// <summary>
    /// 크레인 고장: 아직 시작하지 않은 작업을 다른 동으로 돌린다. 입고대에 도착한 화물과 다른 동에서 처리할 수 없는 작업은 그대로 기다린다.
    /// </summary>
    public async Task MoveWaitingTasksAsync(AsrsDbContext db, int craneNo, CancellationToken ct)
    {
        var waiting = await db.WorkTasks.AsNoTracking()
            .Where(t => t.CraneNo == craneNo && (t.Status == WorkTaskStatus.Sent || t.Status == WorkTaskStatus.Queued)
                && t.TaskType != WorkTaskType.Relocation
                && !db.WmsToWcsMessages.Any(m => m.TaskNo == t.TaskNo && m.MessageType != InterfaceMessageType.TaskCreate
                    && m.Status != InterfaceMessageStatus.Processed))
            .OrderByDescending(t => t.Priority).ThenBy(t => t.TaskNo)
            .ToListAsync(ct);
        var session = await allocator.CreateSessionAsync(db, ct);
        var moved = 0;
        foreach (var task in waiting)
        {
            if (task.TaskType == WorkTaskType.Inbound
                ? await MoveInboundAsync(session, task, ct)
                : await MoveOutboundAsync(session, task, ct))
            {
                moved++;
            }
        }

        logger.LogWarning("{CraneNo}호기 고장: 대기 작업 {Total}건 중 {Moved}건을 다른 동으로 재할당했습니다", craneNo, waiting.Count, moved);
    }

    public void Cancel(AsrsDbContext db, WorkTask task, string reason) =>
        db.SendToWcs(InterfaceMessageType.TaskCancel, task.TaskNo, new TaskCancelPayload(reason), clock.UtcNow);

    private async Task<bool> MoveInboundAsync(AllocationSession session, WorkTask task, CancellationToken ct)
    {
        var pallet = await FindPalletAsync(session.Db, task.Lpn, ct);
        if (pallet.PositionType != PalletPositionType.Expected
            || await allocator.SelectCellAsync(session, pallet, onlyAisle: null, ct) is not { } next)
        {
            return false;
        }

        (await FindCellAsync(session.Db, task.ToPos, ct)).CancelInbound();
        next.ReserveInbound();
        var load = session.Context.GetLoad(next.Aisle);
        load.UsedCells++;
        load.EmptyCells--;
        load.PendingTasks++;
        load.PalletsByItem[pallet.ItemCode] = load.PalletsByItem.GetValueOrDefault(pallet.ItemCode) + 1;
        Send(session.Db, task, task.Lpn, StationCode.Inbound(next.Aisle), next.LocationCode, next.Aisle);
        return true;
    }

    private async Task<bool> MoveOutboundAsync(AllocationSession session, WorkTask task, CancellationToken ct)
    {
        var order = await FindOrderAsync(session.Db, task, ct);
        if (await allocator.SelectStockAsync(session, GetLine(order!, task), ct) is not { } next)
        {
            return false;
        }

        (await FindCellAsync(session.Db, task.FromPos, ct)).CancelOutbound();
        next.Cell.ReserveOutbound();
        session.Context.GetLoad(next.Cell.Aisle).PendingTasks++;
        Send(session.Db, task, next.Pallet.Lpn, next.Cell.LocationCode, StationCode.Outbound(next.Cell.Aisle), next.Cell.Aisle);
        return true;
    }

    private void Send(AsrsDbContext db, WorkTask task, string lpn, string from, string to, int craneNo)
    {
        db.SendToWcs(InterfaceMessageType.TaskReassign, task.TaskNo, new TaskReassignPayload(lpn, from, to, craneNo), clock.UtcNow);
        logger.LogInformation(
            "작업 재할당: {TaskNo} {OldFrom} → {OldTo}에서 {From} → {To}(으)로 변경", task.TaskNo, task.FromPos, task.ToPos, from, to);
    }

    private static WorkOrderLine GetLine(WorkOrder order, WorkTask task) => order.Lines.Single(l => l.LineNo == task.OrderLineNo);

    private static Task<Pallet> FindPalletAsync(AsrsDbContext db, string lpn, CancellationToken ct) =>
        db.Pallets.SingleAsync(p => p.Lpn == lpn, ct);

    private static Task<Location> FindCellAsync(AsrsDbContext db, string code, CancellationToken ct) =>
        db.Locations.SingleAsync(l => l.LocationCode == code, ct);

    private static async Task<WorkOrder?> FindOrderAsync(AsrsDbContext db, WorkTask task, CancellationToken ct) =>
        task.OrderNo is { } orderNo ? await db.WorkOrders.SingleAsync(o => o.OrderNo == orderNo, ct) : null;
}
