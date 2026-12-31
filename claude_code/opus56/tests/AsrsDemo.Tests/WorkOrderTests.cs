using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Orders;

namespace AsrsDemo.Tests;

public class WorkOrderTests
{
    [Fact]
    public void Fully_allocated_order_runs_to_completion()
    {
        var order = CreateOrder(2);
        order.Allocate(Qty(2));
        Assert.Equal(OrderStatus.Allocated, order.Status);

        order.Start();
        order.Start();
        order.CompletePallet(1);
        Assert.Equal(OrderStatus.InProgress, order.Status);
        order.CompletePallet(1);

        Assert.Equal(OrderStatus.Completed, order.Status);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Shortage_makes_the_order_partially_allocated(int allocated)
    {
        var order = CreateOrder(3);

        order.Allocate(Qty(allocated));

        Assert.Equal(OrderStatus.PartiallyAllocated, order.Status);
        Assert.Equal(3 - allocated, order.ShortageQty);
    }

    [Fact]
    public void Partial_order_can_be_reallocated_and_completed()
    {
        var order = CreateOrder(2);
        order.Allocate(Qty(1));
        order.Start();
        order.CompletePallet(1);
        Assert.Equal(OrderStatus.PartiallyAllocated, order.Status);

        order.Allocate(Qty(1));
        Assert.Equal(OrderStatus.Allocated, order.Status);
        order.Start();
        order.CompletePallet(1);

        Assert.Equal(OrderStatus.Completed, order.Status);
    }

    [Fact]
    public void Order_with_open_tasks_cannot_be_cancelled_until_released()
    {
        var order = CreateOrder(1);
        order.Allocate(Qty(1));
        Assert.Throws<InvalidOperationException>(order.Cancel);

        order.ReleasePallet(1);
        order.Cancel();

        Assert.Equal(OrderStatus.Cancelled, order.Status);
    }

    [Fact]
    public void Releasing_the_last_open_pallet_settles_the_order()
    {
        var order = CreateOrder(2);
        order.Allocate(Qty(2));
        order.Start();
        order.CompletePallet(1);

        order.ReleasePallet(1);

        Assert.Equal(OrderStatus.PartiallyAllocated, order.Status);
        Assert.Equal(1, order.ShortageQty);
    }

    [Fact]
    public void Finished_orders_reject_every_change()
    {
        var cancelled = CreateOrder(1);
        cancelled.Cancel();
        var completed = CreateOrder(1);
        completed.Allocate(Qty(1));
        completed.Start();
        completed.CompletePallet(1);

        foreach (var order in new[] { cancelled, completed })
        {
            Assert.Throws<InvalidStateTransitionException>(() => order.Allocate(Qty(0)));
            Assert.Throws<InvalidStateTransitionException>(() => order.CompletePallet(1));
            Assert.Throws<InvalidStateTransitionException>(() => order.ReleasePallet(1));
            Assert.Throws<InvalidStateTransitionException>(order.Cancel);
            Assert.Throws<InvalidOperationException>(order.Start);
            Assert.Throws<InvalidOperationException>(() => order.AddLine("ITEM", null, 1));
        }
    }

    [Fact]
    public void Over_allocation_is_rejected_without_changing_any_line()
    {
        var order = CreateOrder(2);
        order.AddLine("OTHER", null, 1);

        Assert.Throws<ArgumentOutOfRangeException>(
            () => order.Allocate(new Dictionary<int, int> { [1] = 1, [2] = 5 }));

        Assert.All(order.Lines, line => Assert.Equal(0, line.AllocatedQty));
        Assert.Equal(OrderStatus.Created, order.Status);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void Priority_must_be_between_1_and_9(int priority) =>
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new WorkOrder("O1", OrderType.Inbound, priority, "tester", DateTime.UnixEpoch));

    private static Dictionary<int, int> Qty(int qty) => new() { [1] = qty };

    private static WorkOrder CreateOrder(int palletQty)
    {
        var order = new WorkOrder("O1", OrderType.Outbound, 5, "tester", DateTime.UnixEpoch);
        order.AddLine("ITEM", null, palletQty);
        return order;
    }
}
