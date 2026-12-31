using System.Globalization;
using AsrsDemo.Contracts.Messages;
using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Items;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Infrastructure.Settings;
using AsrsDemo.Wms.Policies;
using AsrsDemo.Wms.Stock;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AsrsDemo.Wms.Orders;

/// <summary>
/// 오더의 부족 수량에 셀이나 재고를 할당하고, 파렛트마다 작업과 WCS 지시를 만든다.
/// 같은 셀을 두 번 예약하지 않도록 쓰기 트랜잭션 안에서 호출해야 하며, 저장은 호출한 쪽이 한다.
/// </summary>
public sealed class OrderAllocator(
    IEnumerable<IPutawayPolicy> putawayPolicies,
    IEnumerable<IRetrievalPolicy> retrievalPolicies,
    IOptions<WarehouseLayout> layout,
    IOptions<CraneSpec> craneSpec,
    ISimulationClock clock)
{
    private const int LotItemSuffixLength = 3;

    private readonly TravelTimeCalculator _travelTime = new(craneSpec.Value, layout.Value);

    public async Task<AllocationResult> AllocateAsync(AsrsDbContext db, WorkOrder order, CancellationToken ct)
    {
        var requestedQty = order.ShortageQty;
        var session = await CreateSessionAsync(db, ct);
        var numbers = await NumberIssuer.CreateAsync(db, clock.UtcNow.ToLocalTime(), ct);

        var qtyByLine = order.OrderType == OrderType.Inbound
            ? await AllocateInboundAsync(session, numbers, order, ct)
            : await AllocateOutboundAsync(session, numbers, order, ct);

        order.Allocate(qtyByLine);
        return new AllocationResult(order.OrderNo, requestedQty, qtyByLine.Values.Sum());
    }

    private async Task<Dictionary<int, int>> AllocateInboundAsync(
        AllocationSession session, NumberIssuer numbers, WorkOrder order, CancellationToken ct)
    {
        var policy = putawayPolicies.Single(p => p.Type == session.Context.Settings.Putaway);
        var qtyByLine = new Dictionary<int, int>();
        foreach (var line in order.Lines.Where(l => l.ShortageQty > 0))
        {
            var item = await session.Db.Items.SingleAsync(i => i.ItemCode == line.ItemCode, ct);
            var (lotNo, expireDate) = await GetInboundLotAsync(session.Db, item, line.LotNo, ct);
            var request = new PutawayRequest(item.ItemCode, item.AbcClass, item.PalletWeight, item.HeightClass);

            var allocated = 0;
            while (allocated < line.ShortageQty
                && policy.Select(session.Cells.Where(c => CanPutAway(c, request, session)), request, session.Context) is { } cell)
            {
                var pallet = new Pallet(numbers.NextLpn(), item.ItemCode, lotNo, item.QtyPerPallet, item.PalletWeight, expireDate);
                session.Db.Add(pallet);
                cell.ReserveInbound();

                var load = session.Context.GetLoad(cell.Aisle);
                load.UsedCells++;
                load.EmptyCells--;
                load.PalletsByItem[item.ItemCode] = load.PalletsByItem.GetValueOrDefault(item.ItemCode) + 1;

                SendTask(session, numbers, order, line, WorkTaskType.Inbound, pallet.Lpn,
                    StationCode.Inbound(cell.Aisle), cell.LocationCode, cell.Aisle);
                allocated++;
            }

            qtyByLine[line.LineNo] = allocated;
        }

        return qtyByLine;
    }

    private async Task<Dictionary<int, int>> AllocateOutboundAsync(
        AllocationSession session, NumberIssuer numbers, WorkOrder order, CancellationToken ct)
    {
        var policy = retrievalPolicies.Single(p => p.Type == session.Context.Settings.Retrieval);
        var lines = order.Lines.Where(l => l.ShortageQty > 0).ToList();
        if (policy.RequiresLot && lines.FirstOrDefault(l => l.LotNo is null) is { } missing)
        {
            throw new BusinessRuleException(
                $"출고 정책이 '로트 지정'입니다. 품목 {missing.ItemCode}의 로트를 입력하거나 설정 화면에서 정책을 바꾸세요.");
        }

        var qtyByLine = new Dictionary<int, int>();
        foreach (var line in lines)
        {
            var candidates = await FindStockAsync(session, line, ct);

            var allocated = 0;
            while (allocated < line.ShortageQty && policy.Select(candidates, session.Context) is { } picked)
            {
                candidates.Remove(picked);
                picked.Cell.ReserveOutbound();
                SendTask(session, numbers, order, line, WorkTaskType.Outbound, picked.Pallet.Lpn,
                    picked.Cell.LocationCode, StationCode.Outbound(picked.Cell.Aisle), picked.Cell.Aisle);
                allocated++;
            }

            qtyByLine[line.LineNo] = allocated;
        }

        return qtyByLine;
    }

    /// <summary>이미 있는 파렛트를 넣을 다른 셀을 입고 정책으로 고른다. 없으면 null.</summary>
    /// <param name="onlyAisle">
    /// 크레인이 이미 화물을 싣고 있으면 그 동. 이때는 이런 경우를 위해 남겨 둔 최소 공셀까지 쓴다. null이면 가동 중인 모든 동에서 찾는다.
    /// </param>
    internal async Task<Location?> SelectCellAsync(AllocationSession session, Pallet pallet, int? onlyAisle, CancellationToken ct)
    {
        var item = await session.Db.Items.SingleAsync(i => i.ItemCode == pallet.ItemCode, ct);
        var request = new PutawayRequest(item.ItemCode, item.AbcClass, pallet.Weight, item.HeightClass);
        var policy = putawayPolicies.Single(p => p.Type == session.Context.Settings.Putaway);
        return policy.Select(
            session.Cells.Where(c => onlyAisle is { } aisle
                ? c.Aisle == aisle && c is { Status: LocationStatus.Empty, IsBlocked: false } && c.Fits(request.Weight, request.HeightClass)
                : CanPutAway(c, request, session)),
            request,
            session.Context);
    }

    /// <summary>오더 행에 맞는 재고 하나를 출고 정책으로 고른다. 없으면 null.</summary>
    internal async Task<RetrievalCandidate?> SelectStockAsync(AllocationSession session, WorkOrderLine line, CancellationToken ct)
    {
        var policy = retrievalPolicies.Single(p => p.Type == session.Context.Settings.Retrieval);
        return policy.RequiresLot && line.LotNo is null
            ? null
            : policy.Select(await FindStockAsync(session, line, ct), session.Context);
    }

    /// <summary>오더 행에 할당할 수 있는 재고. 이미 예약된 셀은 Occupied가 아니므로 빠진다.</summary>
    private async Task<List<RetrievalCandidate>> FindStockAsync(AllocationSession session, WorkOrderLine line, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var cells = session.Cells
            .Where(c => c.Status == LocationStatus.Occupied && !c.IsBlocked && session.AvailableCranes.Contains(c.Aisle))
            .ToDictionary(c => c.LocationCode);
        var pallets = await session.Db.Pallets
            .Where(p => p.ItemCode == line.ItemCode && p.PositionType == PalletPositionType.Rack && !p.HoldFlag)
            .ToListAsync(ct);
        return
        [
            .. pallets
                // 방금 보류로 바꿔 아직 저장하지 않은 재고도 뺀다.
                .Where(p => !p.HoldFlag && !StockAge.IsExpired(p.ExpireDate, now) && (line.LotNo is null || p.LotNo == line.LotNo))
                .Where(p => cells.ContainsKey(p.LocationCode!))
                .Select(p => new RetrievalCandidate(p, cells[p.LocationCode!])),
        ];
    }

    /// <summary>모든 입고 정책에 공통인 1단계 필터(6.1).</summary>
    private bool CanPutAway(Location cell, PutawayRequest request, AllocationSession session) =>
        cell.Status == LocationStatus.Empty
        && !cell.IsBlocked
        && cell.Fits(request.Weight, request.HeightClass)
        && request.Weight <= craneSpec.Value.MaxLoadKg
        && session.AvailableCranes.Contains(cell.Aisle)
        && session.Context.GetLoad(cell.Aisle).EmptyCells > session.Context.Settings.MinEmptyCellsPerAisle;

    /// <summary>작업을 만들고 WCS 지시를 같은 트랜잭션에 기록한다.</summary>
    private void SendTask(
        AllocationSession session, NumberIssuer numbers, WorkOrder order, WorkOrderLine line, WorkTaskType type, string lpn, string from, string to, int craneNo)
    {
        var now = clock.UtcNow;
        var task = new WorkTask(
            numbers.NextTaskNo(), type, order.OrderNo, line.LineNo, lpn, from, to, craneNo, order.Priority, now);
        task.MarkSent();
        session.Db.Add(task);
        session.Db.SendToWcs(
            InterfaceMessageType.TaskCreate, task.TaskNo, new TaskCreatePayload(type, lpn, from, to, craneNo, order.Priority), now);
        session.Context.GetLoad(craneNo).PendingTasks++;
    }

    /// <summary>로트를 비우면 입고일과 품목으로 만든다. 이미 있는 로트면 같은 유통기한을 쓴다.</summary>
    private async Task<(string LotNo, DateTime? ExpireDate)> GetInboundLotAsync(
        AsrsDbContext db, Item item, string? requestedLot, CancellationToken ct)
    {
        var today = clock.UtcNow.ToLocalTime().Date;
        var suffix = item.ItemCode.Length <= LotItemSuffixLength ? item.ItemCode : item.ItemCode[^LotItemSuffixLength..];
        var lotNo = requestedLot ?? $"L{today.ToString("yyMMdd", CultureInfo.InvariantCulture)}-{suffix}";

        var existing = await db.Pallets.AsNoTracking()
            .Where(p => p.ItemCode == item.ItemCode && p.LotNo == lotNo)
            .OrderBy(p => p.Lpn)
            .FirstOrDefaultAsync(ct);
        if (existing is not null)
        {
            return (lotNo, existing.ExpireDate);
        }

        // 유통기한은 시각이 없는 날짜라서 표시할 때 시간대를 바꾸지 않는다.
        return (lotNo, item.ShelfLifeDays is { } days ? DateTime.SpecifyKind(today, DateTimeKind.Utc).AddDays(days) : null);
    }

    /// <param name="includeCraneNo">이상이 난 작업을 쥐고 있어도 할당할 수 있는 크레인. 그 작업을 바꿔 이어서 할 때 쓴다.</param>
    internal async Task<AllocationSession> CreateSessionAsync(AsrsDbContext db, CancellationToken ct, int? includeCraneNo = null)
    {
        // 정책은 할당할 때마다 읽어, 설정 화면에서 바꾸면 다음 할당부터 바로 적용된다.
        var settings = await db.LoadSettingsAsync<PolicySettings>(SettingRows.PolicySection, ct);
        var cells = await db.Locations.ToListAsync(ct);
        var cranes = await db.Cranes.AsNoTracking().ToListAsync(ct);
        // 실패한 작업을 조치하기 전에는 크레인이 움직이지 않으므로 새 작업을 주지 않는다.
        var failedCranes = await db.WorkTasks
            .Where(t => t.Status == WorkTaskStatus.Error && t.CraneNo != includeCraneNo)
            .Select(t => t.CraneNo).Distinct().ToListAsync(ct);
        // 취소하면서 셀로 되돌린 화물이 아직 장부에 없으면 그 셀이 비어 보이므로, 반영될 때까지 그 동을 피한다.
        var unsettledCranes = await (
            from message in db.WcsToWmsMessages
            where message.MessageType == InterfaceMessageType.TaskCancelled && message.Status != InterfaceMessageStatus.Processed
            join task in db.WorkTasks on message.TaskNo equals task.TaskNo
            select task.CraneNo).Distinct().ToListAsync(ct);
        var activeTasks = await (
            from task in db.WorkTasks
            where task.Status == WorkTaskStatus.Created || task.Status == WorkTaskStatus.Sent
                || task.Status == WorkTaskStatus.Queued || task.Status == WorkTaskStatus.Executing
            join pallet in db.Pallets on task.Lpn equals pallet.Lpn
            select new { task.CraneNo, task.TaskType, pallet.ItemCode }).ToListAsync(ct);
        var stored = await (
            from pallet in db.Pallets
            where pallet.PositionType == PalletPositionType.Rack
            join cell in db.Locations on pallet.LocationCode equals cell.LocationCode
            group pallet by new { cell.Aisle, pallet.ItemCode } into g
            select new { g.Key.Aisle, g.Key.ItemCode, Count = g.Count() }).ToListAsync(ct);

        var aisles = cells.GroupBy(c => c.Aisle).ToDictionary(g => g.Key, g => new AisleLoad
        {
            TotalCells = g.Count(),
            UsedCells = g.Count(c => c.Status != LocationStatus.Empty),
            EmptyCells = g.Count(c => c.Status == LocationStatus.Empty && !c.IsBlocked),
            PendingTasks = activeTasks.Count(t => t.CraneNo == g.Key),
            PalletsByItem = stored.Where(s => s.Aisle == g.Key).ToDictionary(s => s.ItemCode, s => s.Count),
        });
        foreach (var task in activeTasks.Where(t => t.TaskType == WorkTaskType.Inbound))
        {
            var pallets = aisles[task.CraneNo].PalletsByItem;
            pallets[task.ItemCode] = pallets.GetValueOrDefault(task.ItemCode) + 1;
        }

        return new AllocationSession(
            db,
            cells,
            [.. cranes
                .Where(c => c is { Mode: CraneMode.Auto, State: not (CraneState.Fault or CraneState.EStop) })
                .Select(c => c.CraneNo)
                .Except(failedCranes)
                .Except(unsettledCranes)],
            new PolicyContext(settings, _travelTime, layout.Value, aisles));
    }
}

/// <summary>할당 한 번 동안 쓰는 창고 상태.</summary>
public sealed record AllocationSession(
    AsrsDbContext Db, IReadOnlyList<Location> Cells, HashSet<int> AvailableCranes, PolicyContext Context);
