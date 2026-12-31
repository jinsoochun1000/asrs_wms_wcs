using AsrsDemo.Contracts.Messages;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Infrastructure;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Infrastructure.Seeding;
using AsrsDemo.Simulator;
using AsrsDemo.Wcs;
using AsrsDemo.Wms;
using AsrsDemo.Wms.Orders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace AsrsDemo.Tests;

[Collection(TestDatabase.SequentialCollection)]
public sealed class InterfaceTests : IAsyncLifetime
{
    private OrderFixture _fixture = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private InterfaceMonitorService Monitor =>
        new(_fixture.Database.ContextFactory, NullLogger<InterfaceMonitorService>.Instance);

    public async ValueTask InitializeAsync() => _fixture = await OrderFixture.CreateAsync();

    public ValueTask DisposeAsync()
    {
        _fixture.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Failing_message_is_retried_three_times_then_needs_manual_retry()
    {
        await SendToWcsAsync("T-MISSING");

        for (var retry = 1; retry <= InterfaceMessage.MaxRetryCount; retry++)
        {
            await _fixture.PumpAsync();
            Assert.Equal((InterfaceMessageStatus.New, retry), await StateAsync("T-MISSING"));
        }

        await _fixture.PumpAsync();
        Assert.Equal((InterfaceMessageStatus.Error, 3), await StateAsync("T-MISSING"));
        await _fixture.PumpAsync();
        var row = Assert.Single(await Monitor.GetRecentAsync(InterfaceMessageStatus.Error, "missing", Ct));
        Assert.Contains("T-MISSING", row.ErrorMessage);

        await Monitor.RetryAsync(row.Direction, row.Seq, Ct);
        Assert.Equal((InterfaceMessageStatus.New, 0), await StateAsync("T-MISSING"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => Monitor.RetryAsync(row.Direction, row.Seq, Ct));
    }

    [Fact]
    public async Task Failed_handling_leaves_no_partial_change_and_holds_later_messages_of_the_same_task()
    {
        var order = await _fixture.Orders.RegisterAsync(OrderType.Outbound, 5, [new("ITM-A01", null, 1)], Ct);
        var task = (await _fixture.Orders.GetDetailAsync(order.OrderNo, Ct)).Tasks[0];
        await _fixture.PumpAsync();
        // 적재 보고가 빠져 완료 처리는 실패한다. 다른 작업의 메시지는 계속 처리돼야 한다.
        await _fixture.ReportAsync(task.TaskNo, InterfaceMessageType.TaskStarted, InterfaceMessageType.TaskCompleted, InterfaceMessageType.PickedUp);
        var other = await _fixture.Orders.RegisterAsync(OrderType.Inbound, 5, [new("ITM-A02", null, 1)], Ct);
        var otherTask = (await _fixture.Orders.GetDetailAsync(other.OrderNo, Ct)).Tasks[0];
        for (var i = 0; i < 6; i++)
        {
            await _fixture.PumpAsync();
        }

        var rows = await Monitor.GetRecentAsync(null, task.TaskNo, Ct);
        Assert.Equal(InterfaceMessageStatus.Error, rows.Single(r => r.MessageType == InterfaceMessageType.TaskCompleted).Status);
        Assert.Equal((InterfaceMessageStatus.New, 0), rows.Where(r => r.MessageType == InterfaceMessageType.PickedUp).Select(r => (r.Status, r.RetryCount)).Single());
        Assert.All(await Monitor.GetRecentAsync(null, otherTask.TaskNo, Ct), r => Assert.Equal(InterfaceMessageStatus.Processed, r.Status));
        await using var db = _fixture.Database.Open();
        Assert.DoesNotContain(db.StockTransactions, t => t.TaskNo == task.TaskNo);
        Assert.Equal(0, db.WorkOrders.Single(o => o.OrderNo == order.OrderNo).Lines[0].CompletedQty);
    }

    [Fact]
    public async Task Same_message_id_cannot_be_stored_twice()
    {
        await using var db = _fixture.Database.Open();
        var id = Guid.NewGuid();
        db.Add(new WcsToWmsMessage(id, InterfaceMessageType.TaskAccepted, "T-1", "{}", FixedClock.AtDemoStart.UtcNow));
        await db.SaveChangesAsync(Ct);
        db.Add(new WcsToWmsMessage(id, InterfaceMessageType.TaskAccepted, "T-1", "{}", FixedClock.AtDemoStart.UtcNow));

        await Assert.ThrowsAsync<Microsoft.EntityFrameworkCore.DbUpdateException>(() => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Hosted_services_carry_an_order_to_the_wcs_queue()
    {
        // 화면을 뺀 실제 구성 그대로 실행한다.
        using var database = new TestDatabase();
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection([new("Storage:DataDirectory", database.Paths.DataDirectory)]);
        builder.Services.AddAsrsInfrastructure(builder.Configuration);
        builder.Services.AddAsrsSimulator();
        builder.Services.AddAsrsWcs();
        builder.Services.AddAsrsWms();
        using (var host = builder.Build())
        {
            var services = host.Services;
            await services.GetRequiredService<DatabaseSeeder>().SeedIfEmptyAsync(Ct);
            services.GetRequiredService<SimulationClock>().SetSpeed(20);
            await host.StartAsync(Ct);
            var orders = services.GetRequiredService<OrderService>();
            var order = await orders.RegisterAsync(OrderType.Inbound, 5, [new("ITM-A01", null, 2)], Ct);

            var deadline = DateTime.UtcNow.AddSeconds(20);
            while ((await orders.GetDetailAsync(order.OrderNo, Ct)).Tasks.Any(t => t.Status is WorkTaskStatus.Created or WorkTaskStatus.Sent)
                || (await services.GetRequiredService<InterfaceMonitorService>().GetRecentAsync(null, null, Ct))
                    .Count(m => m is { Status: InterfaceMessageStatus.Processed, MessageType: InterfaceMessageType.TaskAccepted }) < 2)
            {
                Assert.True(DateTime.UtcNow < deadline, "작업이 WCS 큐에 도착하지 않았습니다.");
                await Task.Delay(50, Ct);
            }

            await host.StopAsync(Ct);
        }

        await Serilog.Log.CloseAndFlushAsync();
    }

    private async Task SendToWcsAsync(string taskNo)
    {
        await using var db = _fixture.Database.Open();
        db.SendToWcs(InterfaceMessageType.TaskCancel, taskNo, new TaskCancelPayload("시험"), FixedClock.AtDemoStart.UtcNow);
        await db.SaveChangesAsync(Ct);
    }

    private async Task<(InterfaceMessageStatus, int)> StateAsync(string taskNo)
    {
        var row = Assert.Single(await Monitor.GetRecentAsync(null, taskNo, Ct));
        return (row.Status, row.RetryCount);
    }
}
