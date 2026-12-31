using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Contracts.Messages;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Wms.Orders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.Wms.Interfacing;

/// <summary>WCS의 작업 보고를 받아 재고, 셀, 오더에 반영한다. 작업 상태는 WCS가 관리하므로 바꾸지 않는다.</summary>
public sealed class WcsMessageHandler(TaskReassigner reassigner, ILogger<WcsMessageHandler> logger) : IInterfaceHandler<WcsToWmsMessage>
{
    public async Task HandleAsync(AsrsDbContext db, WcsToWmsMessage message, CancellationToken ct)
    {
        if (message.MessageType is InterfaceMessageType.ManualPickedUp or InterfaceMessageType.ManualStored)
        {
            await MoveManuallyAsync(db, message, ct);
            return;
        }

        var task = await db.WorkTasks.AsNoTracking().SingleOrDefaultAsync(t => t.TaskNo == message.TaskNo, ct)
            ?? throw new InvalidOperationException($"작업 {message.TaskNo}이(가) 없습니다.");
        var report = message.ReadPayload<TaskReportPayload>();

        switch (message.MessageType)
        {
            case InterfaceMessageType.TaskAccepted:
                logger.LogDebug("WCS 접수: {TaskNo}", task.TaskNo);
                break;
            case InterfaceMessageType.TaskStarted:
                (await FindOrderAsync(db, task, ct))?.Start();
                break;
            case InterfaceMessageType.PalletArrived:
                // 프로그램을 다시 시작하면 입고대로 다시 부르므로 두 번 올 수 있다.
                if (await FindPalletAsync(db, task, ct) is { PositionType: PalletPositionType.Expected } arrived)
                {
                    arrived.ArriveAtInboundStation();
                }

                break;
            case InterfaceMessageType.PalletShipped:
                (await FindPalletAsync(db, task, ct)).Ship();
                break;
            case InterfaceMessageType.PickedUp:
                await PickUpAsync(db, task, ct);
                break;
            case InterfaceMessageType.TaskCompleted:
                await CompleteAsync(db, task, report.OccurredAtUtc, ct);
                break;
            case InterfaceMessageType.TaskCancelled:
                await CancelAsync(db, task, report.OccurredAtUtc, ct);
                break;
            case InterfaceMessageType.TaskCancelRejected:
                logger.LogWarning("작업 취소 거부: {TaskNo}, {Reason}", task.TaskNo, report.Reason);
                break;
            case InterfaceMessageType.TaskFailed:
                logger.LogWarning("작업 실패: {TaskNo}, {AlarmCode} {Reason}", task.TaskNo, report.AlarmCode, report.Reason);
                await ReactToFailureAsync(db, task, report.AlarmCode, ct);
                break;
            case InterfaceMessageType.ReassignRequested:
                await reassigner.ChangeDestinationAsync(db, task, ct);
                break;
            default:
                throw new NotSupportedException($"WMS가 처리할 수 없는 메시지입니다: {message.MessageType}");
        }
    }

    /// <summary>이상별 WMS의 처리(8장). 여기 없는 실패는 작업자가 알람 화면에서 고른다.</summary>
    private async Task ReactToFailureAsync(AsrsDbContext db, WorkTask task, string? alarmCode, CancellationToken ct)
    {
        switch (alarmCode)
        {
            case CraneAlarmCodes.DoubleStorage:
                await reassigner.HandleDoubleStorageAsync(db, task, ct);
                break;
            case CraneAlarmCodes.EmptyRetrieval:
                await reassigner.ReplaceStockAsync(db, task, "E102 공출고: 장부의 화물이 없음", ct);
                break;
            case CraneAlarmCodes.Overweight when task.TaskType == WorkTaskType.Inbound:
                reassigner.Cancel(db, task, "과중량으로 입고대에서 반려");
                break;
            case CraneAlarmCodes.Overweight:
                await reassigner.ReplaceStockAsync(db, task, blockReason: null, ct);
                break;
            case CraneAlarmCodes.ForkTimeout:
                await reassigner.MoveWaitingTasksAsync(db, task.CraneNo, ct);
                break;
        }
    }

    /// <summary>수동으로 옮긴 파렛트를 장부에 반영하고, 셀에 넣은 시점에 재배치 이력을 남긴다.</summary>
    private static async Task MoveManuallyAsync(AsrsDbContext db, WcsToWmsMessage message, CancellationToken ct)
    {
        var move = message.ReadPayload<ManualMovePayload>();
        var pallet = await db.Pallets.SingleAsync(p => p.Lpn == move.Lpn, ct);
        var cell = await FindCellAsync(db, move.Position, ct);
        if (message.MessageType == InterfaceMessageType.ManualPickedUp)
        {
            cell.TakeOutManually();
            pallet.MoveOntoCrane();
            return;
        }

        cell.PutInManually();
        pallet.StoreInRack(move.Position, move.OccurredAtUtc);
        var origin = await db.StockTransactions
            .Where(t => t.Lpn == move.Lpn).OrderByDescending(t => t.TxNo).Select(t => t.ToPos).FirstOrDefaultAsync(ct);
        db.Add(new StockTransaction(
            StockTransactionType.Relocation, pallet.Lpn, pallet.ItemCode, pallet.Qty, origin, move.Position, null, move.OccurredAtUtc));
    }

    private static async Task PickUpAsync(AsrsDbContext db, WorkTask task, CancellationToken ct)
    {
        var pallet = await FindPalletAsync(db, task, ct);
        if (task.TaskType == WorkTaskType.Inbound)
        {
            if (pallet.PositionType == PalletPositionType.Expected)
            {
                pallet.ArriveAtInboundStation();
            }
        }
        else
        {
            (await FindCellAsync(db, task.FromPos, ct)).CompleteOutbound();
        }

        pallet.MoveOntoCrane();
    }

    private async Task CompleteAsync(AsrsDbContext db, WorkTask task, DateTime occurredAt, CancellationToken ct)
    {
        // 메시지 번호가 다른 완료 보고가 또 와도 재고는 한 번만 바꾼다.
        if (await db.StockTransactions.AnyAsync(t => t.TaskNo == task.TaskNo, ct))
        {
            logger.LogWarning("이미 반영한 완료 보고를 무시합니다: {TaskNo}", task.TaskNo);
            return;
        }

        var pallet = await FindPalletAsync(db, task, ct);
        if (task.TaskType == WorkTaskType.Outbound)
        {
            pallet.ArriveAtOutboundStation();
        }
        else
        {
            pallet.StoreInRack(task.ToPos, occurredAt);
            (await FindCellAsync(db, task.ToPos, ct)).CompleteInbound();
        }

        var type = task.TaskType switch
        {
            WorkTaskType.Inbound => StockTransactionType.Inbound,
            WorkTaskType.Outbound => StockTransactionType.Outbound,
            _ => StockTransactionType.Relocation,
        };
        db.Add(new StockTransaction(type, pallet.Lpn, pallet.ItemCode, pallet.Qty, task.FromPos, task.ToPos, task.TaskNo, occurredAt));
        (await FindOrderAsync(db, task, ct))?.CompletePallet(task.OrderLineNo!.Value);
    }

    /// <summary>
    /// 취소된 작업의 예약을 풀고 오더의 할당 수량을 되돌린다. 크레인에 실린 뒤 취소됐으면 작업자가 화물을 치웠거나 꺼낸 셀로 되돌린 것이다.
    /// </summary>
    private static async Task CancelAsync(AsrsDbContext db, WorkTask task, DateTime occurredAt, CancellationToken ct)
    {
        if (task.TaskType != WorkTaskType.Inbound)
        {
            var source = await FindCellAsync(db, task.FromPos, ct);
            var pallet = await FindPalletAsync(db, task, ct);
            if (pallet.PositionType == PalletPositionType.Crane)
            {
                source.PutInManually();
                pallet.StoreInRack(task.FromPos, occurredAt);
            }
            else
            {
                source.CancelOutbound();
            }
        }

        if (task.TaskType != WorkTaskType.Outbound)
        {
            (await FindCellAsync(db, task.ToPos, ct)).CancelInbound();
        }

        if (task.TaskType == WorkTaskType.Inbound)
        {
            (await FindPalletAsync(db, task, ct)).Return();
        }

        (await FindOrderAsync(db, task, ct))?.ReleasePallet(task.OrderLineNo!.Value);
    }

    private static Task<Pallet> FindPalletAsync(AsrsDbContext db, WorkTask task, CancellationToken ct) =>
        db.Pallets.SingleAsync(p => p.Lpn == task.Lpn, ct);

    private static Task<Location> FindCellAsync(AsrsDbContext db, string code, CancellationToken ct) =>
        db.Locations.SingleAsync(l => l.LocationCode == code, ct);

    private static async Task<WorkOrder?> FindOrderAsync(AsrsDbContext db, WorkTask task, CancellationToken ct) =>
        task.OrderNo is { } orderNo ? await db.WorkOrders.SingleAsync(o => o.OrderNo == orderNo, ct) : null;
}
