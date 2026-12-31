using AsrsDemo.Contracts.Messages;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Infrastructure.Settings;
using AsrsDemo.Wcs.Interfacing;
using AsrsDemo.Wms.Interfacing;
using AsrsDemo.Wms.Orders;
using AsrsDemo.Wms.Policies;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AsrsDemo.Tests;

/// <summary>기본 데모 데이터 위에서 오더 서비스와 양방향 인터페이스를 시계 없이 직접 돌린다.</summary>
internal sealed class OrderFixture : IDisposable
{
    private OrderFixture(TestDatabase database)
    {
        Database = database;
        var allocator = new OrderAllocator(
            [new NearestPutawayPolicy(), new AisleBalancePutawayPolicy(), new AbcZonePutawayPolicy(), new WeightedPutawayPolicy()],
            [
                new FifoRetrievalPolicy(), new FefoRetrievalPolicy(), new LifoRetrievalPolicy(),
                new NearestRetrievalPolicy(), new LotSpecifiedRetrievalPolicy(),
            ],
            Options.Create(new WarehouseLayout()), Options.Create(new CraneSpec()), FixedClock.AtDemoStart);
        Orders = new OrderService(
            database.ContextFactory, allocator, FixedClock.AtDemoStart, NullLogger<OrderService>.Instance);
        ToWcs = new InterfacePump<WmsToWcsMessage>(
            database.ContextFactory, new WmsMessageHandler(FixedClock.AtDemoStart, NullLogger<WmsMessageHandler>.Instance),
            FixedClock.AtDemoStart, NullLogger<InterfacePump<WmsToWcsMessage>>.Instance);
        ToWms = new InterfacePump<WcsToWmsMessage>(
            database.ContextFactory, new WcsMessageHandler(
                new TaskReassigner(allocator, FixedClock.AtDemoStart, NullLogger<TaskReassigner>.Instance), NullLogger<WcsMessageHandler>.Instance),
            FixedClock.AtDemoStart, NullLogger<InterfacePump<WcsToWmsMessage>>.Instance);
    }

    public TestDatabase Database { get; }

    public OrderService Orders { get; }

    public InterfacePump<WmsToWcsMessage> ToWcs { get; }

    public InterfacePump<WcsToWmsMessage> ToWms { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<OrderFixture> CreateAsync() => new(await TestDatabase.CreateSeededAsync());

    /// <summary>한 주기 처리: WCS가 받고, WMS가 응답을 받는다.</summary>
    public async Task PumpAsync()
    {
        await ToWcs.ProcessPendingAsync(Ct);
        await ToWms.ProcessPendingAsync(Ct);
    }

    public async Task ChangePolicyAsync(PolicySettings policy)
    {
        await using var db = Database.Open();
        await db.UpsertSettingsAsync(SettingRows.From(policy), Ct);
        await db.SaveChangesAsync(Ct);
    }

    /// <summary>크레인 실행 관리(6단계) 대신 WCS의 보고 메시지를 직접 넣는다. 처리는 하지 않는다.</summary>
    public async Task ReportAsync(string taskNo, params InterfaceMessageType[] types)
    {
        await using var db = Database.Open();
        var task = db.WorkTasks.Single(t => t.TaskNo == taskNo);
        foreach (var type in types)
        {
            if (type == InterfaceMessageType.TaskStarted)
            {
                task.Start(FixedClock.AtDemoStart.UtcNow);
            }
            else if (type == InterfaceMessageType.TaskCompleted && task.CompletedAt is null)
            {
                task.Complete(FixedClock.AtDemoStart.UtcNow);
            }

            db.SendToWms(type, taskNo, new TaskReportPayload(FixedClock.AtDemoStart.UtcNow), FixedClock.AtDemoStart.UtcNow);
            // 메시지 순번이 보낸 순서와 같도록 하나씩 저장한다.
            await db.SaveChangesAsync(Ct);
        }
    }

    public void Dispose() => Database.Dispose();
}
