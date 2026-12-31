using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Items;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Wms.Orders;
using Microsoft.EntityFrameworkCore;

namespace AsrsDemo.Tests;

public sealed class OrderServiceTests : IAsyncLifetime
{
    private const InterfaceMessageType Started = InterfaceMessageType.TaskStarted;
    private const InterfaceMessageType PickedUp = InterfaceMessageType.PickedUp;
    private const InterfaceMessageType Completed = InterfaceMessageType.TaskCompleted;

    private OrderFixture _fixture = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _fixture = await OrderFixture.CreateAsync();

    public ValueTask DisposeAsync()
    {
        _fixture.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Inbound_order_reserves_cells_and_sends_tasks_together()
    {
        var item = Query(db => db.Items.First(i => i.ShelfLifeDays != null));

        var result = await InboundAsync(item.ItemCode, 3);

        Assert.Equal(("IN-20260101-0001", 3, 0), (result.OrderNo, result.AllocatedQty, result.ShortageQty));
        var detail = await _fixture.Orders.GetDetailAsync(result.OrderNo, Ct);
        Assert.Equal(["T-20260101-00001", "T-20260101-00002", "T-20260101-00003"], detail.Tasks.Select(t => t.TaskNo));
        Assert.Equal(["P00000361", "P00000362", "P00000363"], detail.Tasks.Select(t => t.Lpn));
        Assert.All(detail.Tasks, t =>
        {
            Assert.Equal((WorkTaskStatus.Sent, StationCode.Inbound(t.CraneNo)), (t.Status, t.FromPos));
            Assert.Equal($"L260101-{item.ItemCode[^3..]}", t.LotNo);
            Assert.Equal(new DateTime(2026, 1, 1).AddDays(item.ShelfLifeDays!.Value), t.ExpireDate);
            Assert.Equal(LocationStatus.InReserved, Cell(t.ToPos).Status);
        });
        Assert.Equal(3, Query(db => db.WmsToWcsMessages.Count(m => m.MessageType == InterfaceMessageType.TaskCreate)));
        // 아직 도착하지 않은 파렛트는 재고가 아니다.
        Assert.Equal(360, StockCount());
    }

    [Fact]
    public async Task Completed_inbound_becomes_stock_once()
    {
        var order = await InboundAsync("ITM-A01", 1);
        var task = await SingleTaskAsync(order);
        await _fixture.PumpAsync();
        await _fixture.ReportAsync(task.TaskNo, Started, PickedUp, Completed);

        // 같은 메시지를 몇 번 처리해도, 다른 번호로 다시 보내도 한 번만 반영된다.
        await _fixture.PumpAsync();
        var seq = Query(db => db.WcsToWmsMessages.Single(m => m.MessageType == Completed).Seq);
        Assert.True(await _fixture.ToWms.ProcessAsync(seq, Ct));
        await _fixture.ReportAsync(task.TaskNo, Completed);
        await _fixture.PumpAsync();

        Assert.Equal(361, StockCount());
        Assert.Single(Query(db => db.StockTransactions.Where(t => t.TaskNo == task.TaskNo).ToList()));
        Assert.Equal(LocationStatus.Occupied, Cell(task.ToPos).Status);
        Assert.Equal(OrderStatus.Completed, Order(order).Status);
        Assert.Equal(1, Order(order).Lines[0].CompletedQty);
        Assert.DoesNotContain(Query(db => db.WcsToWmsMessages.ToList()), m => m.Status != InterfaceMessageStatus.Processed);
    }

    [Fact]
    public async Task Completed_outbound_empties_the_cell_when_picked_up()
    {
        var order = await OutboundAsync("ITM-A01", 1);
        var task = await SingleTaskAsync(order);
        Assert.Equal(LocationStatus.OutReserved, Cell(task.FromPos).Status);
        await _fixture.PumpAsync();

        await _fixture.ReportAsync(task.TaskNo, Started, PickedUp);
        await _fixture.PumpAsync();
        Assert.Equal(LocationStatus.Empty, Cell(task.FromPos).Status);
        Assert.Equal((PalletPositionType.Crane, null), Pallet(task.Lpn));
        Assert.Equal(OrderStatus.InProgress, Order(order).Status);

        await _fixture.ReportAsync(task.TaskNo, Completed);
        await _fixture.PumpAsync();
        Assert.Equal((PalletPositionType.OutboundStation, null), Pallet(task.Lpn));
        Assert.Equal((359, OrderStatus.Completed), (StockCount(), Order(order).Status));
    }

    [Fact]
    public async Task Concurrent_inbound_orders_never_reserve_the_same_cell()
    {
        var results = await Task.WhenAll(
            Enumerable.Range(0, 12).Select(i => Task.Run(() => InboundAsync($"ITM-A0{(i % 5) + 1}", 5))));

        Assert.All(results, r => Assert.Equal(0, r.ShortageQty));
        Assert.Equal(12, results.Select(r => r.OrderNo).Distinct().Count());
        var tasks = Query(db => db.WorkTasks.ToList());
        Assert.Equal(60, tasks.Select(t => t.ToPos).Distinct().Count());
        Assert.Equal(60, tasks.Select(t => t.Lpn).Distinct().Count());
        Assert.Equal(60, Query(db => db.Locations.Count(l => l.Status == LocationStatus.InReserved)));
    }

    [Theory]
    [InlineData(PutawayPolicyType.Nearest)]
    [InlineData(PutawayPolicyType.AisleBalance)]
    [InlineData(PutawayPolicyType.AbcZone)]
    [InlineData(PutawayPolicyType.Weighted)]
    public async Task Every_putaway_policy_keeps_the_minimum_empty_cells(PutawayPolicyType type)
    {
        await _fixture.ChangePolicyAsync(new PolicySettings { Putaway = type, MinEmptyCellsPerAisle = 20 });
        // 높이와 중량 때문에 못 넣는 셀이 없도록 가벼운 Low 품목을 쓴다.
        Change(db => db.Add(new Item("LIGHT", "가벼운 품목", AbcClass.B, 1, 10, HeightClass.Low, null, 0)));

        var result = await InboundAsync("LIGHT", 300);

        // 공셀 240개 중 동마다 20개를 남긴다.
        Assert.Equal((180, 120), (result.AllocatedQty, result.ShortageQty));
        Assert.Equal([20, 20, 20], EmptyByAisle());
        Assert.Equal(OrderStatus.PartiallyAllocated, Order(result).Status);
    }

    [Fact]
    public async Task Putaway_skips_blocked_low_heavy_and_faulted_cells()
    {
        Change(db =>
        {
            foreach (var cell in db.Locations.Where(l => l.Aisle == 3 && l.Status == LocationStatus.Empty).ToList())
            {
                cell.Block("점검");
            }

            db.Cranes.Single(c => c.CraneNo == 2).ChangeState(CraneState.Fault, CranePosition.Station);
            db.Add(new Item("TALL", "높은 품목", AbcClass.A, 10, 10, HeightClass.High, null, 0));
            db.Add(new Item("HEAVY", "너무 무거운 품목", AbcClass.A, 1001, 1, HeightClass.Low, null, 0));
        });

        var tall = await _fixture.Orders.GetDetailAsync((await InboundAsync("TALL", 5)).OrderNo, Ct);

        Assert.Equal(5, tall.Tasks.Count);
        Assert.All(tall.Tasks, t => Assert.Equal((1, HeightClass.High), (t.CraneNo, Cell(t.ToPos).HeightClass)));
        Assert.Equal(1, (await InboundAsync("HEAVY", 1)).ShortageQty);
    }

    [Fact]
    public async Task Outbound_skips_held_expired_blocked_and_manual_crane_stock()
    {
        var stock = Query(db => (
            from pallet in db.Pallets
            join cell in db.Locations on pallet.LocationCode equals cell.LocationCode
            where pallet.ItemCode == "ITM-A01"
            orderby pallet.InboundAt, pallet.Lpn
            select new { pallet.Lpn, cell.LocationCode, cell.Aisle }).ToList());
        Change(db =>
        {
            db.Pallets.Single(p => p.Lpn == stock[0].Lpn).SetHold(true);
            db.Locations.Single(l => l.LocationCode == stock[1].LocationCode).Block("점검");
            db.Cranes.Single(c => c.CraneNo == 3).ChangeMode(CraneMode.Manual);
        });
        Query(db => db.Database.ExecuteSql($"UPDATE Pallet SET ExpireDate = '2025-12-31 00:00:00' WHERE Lpn = {stock[2].Lpn}"));

        var result = await OutboundAsync("ITM-A01", stock.Count);

        var expected = stock.Skip(3).Where(s => s.Aisle != 3).Select(s => s.Lpn).Order().ToList();
        Assert.NotEmpty(expected);
        var tasks = (await _fixture.Orders.GetDetailAsync(result.OrderNo, Ct)).Tasks;
        Assert.Equal(expected, tasks.Select(t => t.Lpn).Order());
        Assert.Equal((OrderStatus.PartiallyAllocated, stock.Count - expected.Count), (Order(result).Status, Order(result).ShortageQty));
    }

    [Fact]
    public async Task Retrieval_follows_the_policy_and_the_requested_lot()
    {
        var pallets = Query(db => db.Pallets.Where(p => p.ItemCode == "ITM-A01").OrderBy(p => p.InboundAt).ToList());

        Assert.Equal(pallets[0].InboundAt, (await SingleTaskAsync(await OutboundAsync("ITM-A01", 1))).InboundAt);
        // 바꾼 정책은 다음 할당부터 적용된다.
        await _fixture.ChangePolicyAsync(new PolicySettings { Retrieval = RetrievalPolicyType.Lifo });
        Assert.Equal(pallets[^1].InboundAt, (await SingleTaskAsync(await OutboundAsync("ITM-A01", 1))).InboundAt);

        var lot = pallets[pallets.Count / 2].LotNo;
        await _fixture.ChangePolicyAsync(new PolicySettings { Retrieval = RetrievalPolicyType.LotSpecified });
        await Assert.ThrowsAsync<BusinessRuleException>(() => OutboundAsync("ITM-A01", 1));
        var byLot = await _fixture.Orders.RegisterAsync(OrderType.Outbound, 5, [new("ITM-A01", lot, 999)], Ct);
        var tasks = (await _fixture.Orders.GetDetailAsync(byLot.OrderNo, Ct)).Tasks;
        Assert.NotEmpty(tasks);
        Assert.All(tasks, t => Assert.Equal(lot, t.LotNo));
        // 실패한 등록은 아무것도 남기지 않는다.
        Assert.Equal(3, Query(db => db.WorkOrders.Count()));
    }

    [Fact]
    public async Task Same_item_on_two_lines_never_shares_a_pallet()
    {
        var count = Query(db => db.Pallets.Count(p => p.ItemCode == "ITM-A01"));

        var result = await _fixture.Orders.RegisterAsync(
            OrderType.Outbound, 5, [new("ITM-A01", null, count - 1), new("ITM-A01", " ", 5)], Ct);

        Assert.Equal((count, 4), (result.AllocatedQty, result.ShortageQty));
        Assert.Equal(count, Query(db => db.WorkTasks.Select(t => t.Lpn).Distinct().Count()));
    }

    [Fact]
    public async Task Shortage_can_be_reallocated_after_stock_becomes_available()
    {
        Change(db => db.Pallets.Where(p => p.ItemCode == "ITM-A01").ToList().ForEach(p => p.SetHold(true)));
        var order = await OutboundAsync("ITM-A01", 2);
        Assert.Equal((0, OrderStatus.PartiallyAllocated), (order.AllocatedQty, Order(order).Status));
        Change(db => db.Pallets.Where(p => p.ItemCode == "ITM-A01").ToList().ForEach(p => p.SetHold(false)));

        var again = await _fixture.Orders.ReallocateAsync(order.OrderNo, Ct);

        Assert.Equal((2, 0), (again.AllocatedQty, again.ShortageQty));
        Assert.Equal(OrderStatus.Allocated, Order(order).Status);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _fixture.Orders.ReallocateAsync(order.OrderNo, Ct));
    }

    [Fact]
    public async Task Cancelled_order_releases_every_reservation()
    {
        var inbound = await InboundAsync("ITM-A01", 2);
        var outbound = await OutboundAsync("ITM-A02", 2);
        await _fixture.PumpAsync();

        await _fixture.Orders.CancelOrderAsync(inbound.OrderNo, Ct);
        await _fixture.Orders.CancelOrderAsync(outbound.OrderNo, Ct);
        Assert.True(Order(inbound).CancelRequested);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _fixture.Orders.CancelOrderAsync(inbound.OrderNo, Ct));
        await _fixture.PumpAsync();

        Assert.Equal((OrderStatus.Cancelled, OrderStatus.Cancelled), (Order(inbound).Status, Order(outbound).Status));
        Assert.Equal(0, Query(db => db.Locations.Count(l => l.Status == LocationStatus.InReserved || l.Status == LocationStatus.OutReserved)));
        Assert.Equal(2, Query(db => db.Pallets.Count(p => p.PositionType == PalletPositionType.Returned)));
        Assert.All(Query(db => db.WorkTasks.ToList()), t => Assert.Equal(WorkTaskStatus.Cancelled, t.Status));
        Assert.Equal(360, StockCount());
    }

    [Fact]
    public async Task Running_task_finishes_before_the_order_is_cancelled()
    {
        var order = await OutboundAsync("ITM-A01", 2);
        await _fixture.PumpAsync();
        var running = (await _fixture.Orders.GetDetailAsync(order.OrderNo, Ct)).Tasks[0];
        await _fixture.ReportAsync(running.TaskNo, Started, PickedUp);
        await _fixture.PumpAsync();

        await _fixture.Orders.CancelOrderAsync(order.OrderNo, Ct);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _fixture.Orders.CancelTaskAsync(running.TaskNo, Ct));
        await _fixture.PumpAsync();
        Assert.Equal((OrderStatus.InProgress, true), (Order(order).Status, Order(order).CancelRequested));

        await _fixture.ReportAsync(running.TaskNo, Completed);
        await _fixture.PumpAsync();
        Assert.Equal((OrderStatus.Cancelled, 1), (Order(order).Status, Order(order).Lines[0].CompletedQty));
    }

    [Fact]
    public async Task Cancelled_task_leaves_a_shortage_and_repeated_requests_are_harmless()
    {
        var order = await InboundAsync("ITM-A01", 2);
        var task = (await _fixture.Orders.GetDetailAsync(order.OrderNo, Ct)).Tasks[1];

        await _fixture.Orders.CancelTaskAsync(task.TaskNo, Ct);
        await _fixture.Orders.CancelTaskAsync(task.TaskNo, Ct);
        await _fixture.PumpAsync();

        Assert.Equal((OrderStatus.PartiallyAllocated, 1), (Order(order).Status, Order(order).ShortageQty));
        Assert.Equal(LocationStatus.Empty, Cell(task.ToPos).Status);
        Assert.Equal(0, Query(db => db.WcsToWmsMessages.Count(m => m.Status != InterfaceMessageStatus.Processed)));
    }

    [Fact]
    public async Task Late_cancel_is_rejected_by_the_wcs()
    {
        var order = await OutboundAsync("ITM-A01", 1);
        var task = await SingleTaskAsync(order);
        await _fixture.ToWcs.ProcessPendingAsync(Ct);

        // 취소를 보낸 직후, WCS가 읽기 전에 작업이 시작된 경우
        await _fixture.Orders.CancelTaskAsync(task.TaskNo, Ct);
        await _fixture.ReportAsync(task.TaskNo, Started);
        await _fixture.PumpAsync();

        Assert.Contains(Query(db => db.WcsToWmsMessages.ToList()), m => m.MessageType == InterfaceMessageType.TaskCancelRejected);
        Assert.Equal(LocationStatus.OutReserved, Cell(task.FromPos).Status);
        Assert.Equal(OrderStatus.InProgress, Order(order).Status);
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(1000, 5)]
    [InlineData(1, 0)]
    [InlineData(1, 10)]
    public async Task Invalid_orders_are_rejected(int qty, int priority) =>
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            _fixture.Orders.RegisterAsync(OrderType.Inbound, priority, [new("ITM-A01", null, qty)], Ct));

    [Fact]
    public async Task Unknown_item_and_empty_order_are_rejected()
    {
        await Assert.ThrowsAsync<BusinessRuleException>(() => InboundAsync("NOPE", 1));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _fixture.Orders.RegisterAsync(OrderType.Inbound, 5, [], Ct));
        Assert.Empty(await _fixture.Orders.GetOrdersAsync(OrderType.Inbound, openOnly: false, Ct));
    }

    private Task<AllocationResult> InboundAsync(string itemCode, int qty) =>
        _fixture.Orders.RegisterAsync(OrderType.Inbound, 5, [new(itemCode, null, qty)], Ct);

    private Task<AllocationResult> OutboundAsync(string itemCode, int qty) =>
        _fixture.Orders.RegisterAsync(OrderType.Outbound, 5, [new(itemCode, null, qty)], Ct);

    private async Task<OrderTaskRow> SingleTaskAsync(AllocationResult order) =>
        Assert.Single((await _fixture.Orders.GetDetailAsync(order.OrderNo, Ct)).Tasks);

    private WorkOrder Order(AllocationResult order) => Query(db => db.WorkOrders.Single(o => o.OrderNo == order.OrderNo));

    private Location Cell(string code) => Query(db => db.Locations.Single(l => l.LocationCode == code));

    private (PalletPositionType, string?) Pallet(string lpn) =>
        Query(db => db.Pallets.Where(p => p.Lpn == lpn).AsEnumerable().Select(p => (p.PositionType, p.LocationCode)).Single());

    private int StockCount() => Query(db => db.Pallets.Count(p => p.PositionType == PalletPositionType.Rack));

    private List<int> EmptyByAisle() => Query(db => db.Locations
        .Where(l => l.Status == LocationStatus.Empty).GroupBy(l => l.Aisle).OrderBy(g => g.Key).Select(g => g.Count()).ToList());

    private T Query<T>(Func<AsrsDbContext, T> query)
    {
        using var db = _fixture.Database.Open();
        return query(db);
    }

    private void Change(Action<AsrsDbContext> change)
    {
        using var db = _fixture.Database.Open();
        change(db);
        db.SaveChanges();
    }
}
