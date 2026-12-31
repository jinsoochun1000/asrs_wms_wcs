using AsrsDemo.Contracts.Messages;
using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.Wms.Orders;

public sealed class OrderService(
    IDbContextFactory<AsrsDbContext> contextFactory,
    OrderAllocator allocator,
    ISimulationClock clock,
    ILogger<OrderService> logger)
{
    /// <summary>화면에 보여주는 최근 오더 수.</summary>
    public const int MaxRows = 300;

    /// <summary>한 행에 입력할 수 있는 최대 파렛트 수.</summary>
    public const int MaxPalletQty = 999;

    private const string DefaultRequester = "작업자";

    /// <summary>오더를 등록하고 바로 할당한다. 오더, 예약, 작업, WCS 지시는 한 트랜잭션으로 저장된다.</summary>
    public async Task<AllocationResult> RegisterAsync(
        OrderType type, int priority, IReadOnlyList<OrderLineInput> lines, CancellationToken ct = default,
        string requestedBy = DefaultRequester)
    {
        if (priority is < WorkOrder.MinPriority or > WorkOrder.MaxPriority)
        {
            throw new BusinessRuleException($"우선순위는 {WorkOrder.MinPriority}~{WorkOrder.MaxPriority}여야 합니다.");
        }

        if (lines.Count == 0)
        {
            throw new BusinessRuleException("오더에 품목을 하나 이상 추가하세요.");
        }

        if (lines.Any(l => l.PalletQty is < 1 or > MaxPalletQty))
        {
            throw new BusinessRuleException($"파렛트 수는 1~{MaxPalletQty}이어야 합니다.");
        }

        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var codes = lines.Select(l => l.ItemCode).Distinct().ToList();
        var known = await db.Items.Where(i => codes.Contains(i.ItemCode)).Select(i => i.ItemCode).ToListAsync(ct);
        if (codes.Except(known).ToList() is { Count: > 0 } unknown)
        {
            throw new BusinessRuleException($"등록되지 않은 품목입니다: {string.Join(", ", unknown)}");
        }

        var now = clock.UtcNow;
        var order = new WorkOrder(
            await NumberIssuer.NextOrderNoAsync(db, type, now.ToLocalTime(), ct), type, priority, requestedBy, now);
        foreach (var line in lines)
        {
            order.AddLine(line.ItemCode, string.IsNullOrWhiteSpace(line.LotNo) ? null : line.LotNo.Trim(), line.PalletQty);
        }

        db.Add(order);
        var result = await allocator.AllocateAsync(db, order, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        logger.LogInformation(
            "오더 등록: {OrderNo}, 요청 {Requested}, 할당 {Allocated}", result.OrderNo, result.RequestedQty, result.AllocatedQty);
        return result;
    }

    /// <summary>부족분을 다시 할당한다.</summary>
    public async Task<AllocationResult> ReallocateAsync(string orderNo, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var order = await FindAsync(db, orderNo, ct);
        if (order.CancelRequested || order.Status is not (OrderStatus.PartiallyAllocated or OrderStatus.InProgress) || order.ShortageQty == 0)
        {
            throw new BusinessRuleException($"오더 {orderNo}은(는) 재할당할 부족 수량이 없거나 이미 끝난 오더입니다.");
        }

        var result = await allocator.AllocateAsync(db, order, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        logger.LogInformation(
            "오더 재할당: {OrderNo}, 부족 {Requested}, 할당 {Allocated}", orderNo, result.RequestedQty, result.AllocatedQty);
        return result;
    }

    /// <summary>
    /// 오더 취소를 요청한다. 시작하지 않은 작업은 WCS에 취소를 보내고, 이미 실행 중인 작업은 끝까지 진행한다.
    /// </summary>
    public async Task CancelOrderAsync(string orderNo, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var order = await FindAsync(db, orderNo, ct);
        if (order.CancelRequested || order.Status is OrderStatus.Completed or OrderStatus.Cancelled)
        {
            throw new BusinessRuleException($"오더 {orderNo}은(는) 이미 끝났거나 취소 중입니다.");
        }

        order.RequestCancel();
        var tasks = await db.WorkTasks.AsNoTracking()
            .Where(t => t.OrderNo == orderNo && (t.Status == WorkTaskStatus.Sent || t.Status == WorkTaskStatus.Queued))
            .OrderBy(t => t.TaskNo)
            .ToListAsync(ct);
        tasks.ForEach(t => SendCancel(db, t, "오더 취소"));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        logger.LogInformation("오더 취소 요청: {OrderNo}, 취소할 작업 {Count}건", orderNo, tasks.Count);
    }

    /// <summary>시작하지 않은 작업 하나의 취소를 WCS에 요청한다. 예약은 WCS가 취소를 알려오면 풀린다.</summary>
    public async Task CancelTaskAsync(string taskNo, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var task = await db.WorkTasks.AsNoTracking().SingleOrDefaultAsync(t => t.TaskNo == taskNo, ct)
            ?? throw new BusinessRuleException($"작업 {taskNo}을(를) 찾을 수 없습니다.");
        if (task.Status is not (WorkTaskStatus.Sent or WorkTaskStatus.Queued))
        {
            throw new BusinessRuleException($"작업 {taskNo}은(는) 이미 시작됐거나 끝나서 취소할 수 없습니다.");
        }

        SendCancel(db, task, "작업자 취소");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        logger.LogInformation("작업 취소 요청: {TaskNo}", taskNo);
    }

    /// <summary>여러 오더를 합친 진행 상황.</summary>
    public async Task<OrderProgress> GetProgressAsync(IReadOnlyList<string> orderNos, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var lines = await db.WorkOrderLines.AsNoTracking().Where(l => orderNos.Contains(l.OrderNo))
            .Select(l => new { l.PalletQty, l.AllocatedQty, l.CompletedQty }).ToListAsync(ct);
        return new OrderProgress(lines.Sum(l => l.PalletQty), lines.Sum(l => l.AllocatedQty), lines.Sum(l => l.CompletedQty));
    }

    /// <summary>최근 오더를 새것부터 돌려준다.</summary>
    /// <param name="openOnly">완료되거나 취소된 오더를 제외한다.</param>
    public async Task<IReadOnlyList<OrderRow>> GetOrdersAsync(OrderType type, bool openOnly, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var query = db.WorkOrders.AsNoTracking().Where(o => o.OrderType == type);
        if (openOnly)
        {
            query = query.Where(o => o.Status != OrderStatus.Completed && o.Status != OrderStatus.Cancelled);
        }

        var orders = await query.OrderByDescending(o => o.CreatedAt).ThenByDescending(o => o.OrderNo).Take(MaxRows).ToListAsync(ct);
        var names = await db.Items.AsNoTracking().ToDictionaryAsync(i => i.ItemCode, i => i.Name, ct);
        return [.. orders.Select(o => new OrderRow(
            o.OrderNo, o.Status, o.CancelRequested, o.Priority, o.RequestedBy, o.CreatedAt,
            o.Lines.Count == 1
                ? names[o.Lines[0].ItemCode]
                : $"{names[o.Lines.MinBy(l => l.LineNo)!.ItemCode]} 외 {o.Lines.Count - 1}건",
            o.Lines.Sum(l => l.PalletQty), o.Lines.Sum(l => l.AllocatedQty), o.Lines.Sum(l => l.CompletedQty)))];
    }

    public async Task<OrderDetail> GetDetailAsync(string orderNo, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var lines = await (
            from line in db.WorkOrderLines.AsNoTracking()
            where line.OrderNo == orderNo
            join item in db.Items on line.ItemCode equals item.ItemCode
            orderby line.LineNo
            select new OrderLineRow(
                line.LineNo, line.ItemCode, item.Name, line.LotNo, line.PalletQty, line.AllocatedQty, line.CompletedQty)).ToListAsync(ct);
        var tasks = await (
            from task in db.WorkTasks.AsNoTracking()
            where task.OrderNo == orderNo
            join pallet in db.Pallets on task.Lpn equals pallet.Lpn
            join item in db.Items on pallet.ItemCode equals item.ItemCode
            orderby task.TaskNo
            select new OrderTaskRow(
                task.TaskNo, task.OrderLineNo!.Value, task.Status, task.Lpn, item.ItemCode, item.Name, pallet.LotNo, pallet.Qty,
                pallet.InboundAt, pallet.ExpireDate, task.FromPos, task.ToPos, task.CraneNo, task.StartedAt, task.CompletedAt)).ToListAsync(ct);
        return new OrderDetail(lines, tasks);
    }

    private void SendCancel(AsrsDbContext db, WorkTask task, string reason) =>
        db.SendToWcs(InterfaceMessageType.TaskCancel, task.TaskNo, new TaskCancelPayload(reason), clock.UtcNow);

    private static async Task<WorkOrder> FindAsync(AsrsDbContext db, string orderNo, CancellationToken ct) =>
        await db.WorkOrders.SingleOrDefaultAsync(o => o.OrderNo == orderNo, ct)
        ?? throw new BusinessRuleException($"오더 {orderNo}을(를) 찾을 수 없습니다.");
}
