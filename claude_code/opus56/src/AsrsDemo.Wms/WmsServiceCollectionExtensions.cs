using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Wms.Dashboard;
using AsrsDemo.Wms.Demo;
using AsrsDemo.Wms.History;
using AsrsDemo.Wms.Integrity;
using AsrsDemo.Wms.Interfacing;
using AsrsDemo.Wms.Items;
using AsrsDemo.Wms.Orders;
using AsrsDemo.Wms.Policies;
using AsrsDemo.Wms.Racks;
using AsrsDemo.Wms.Relocation;
using AsrsDemo.Wms.Stock;
using Microsoft.Extensions.DependencyInjection;

namespace AsrsDemo.Wms;

public static class WmsServiceCollectionExtensions
{
    public static IServiceCollection AddAsrsWms(this IServiceCollection services) =>
        services
            .AddSingleton<ItemService>()
            .AddSingleton<StockService>()
            .AddSingleton<RackService>()
            .AddSingleton<HistoryService>()
            .AddSingleton<IPutawayPolicy, NearestPutawayPolicy>()
            .AddSingleton<IPutawayPolicy, AisleBalancePutawayPolicy>()
            .AddSingleton<IPutawayPolicy, AbcZonePutawayPolicy>()
            .AddSingleton<IPutawayPolicy, WeightedPutawayPolicy>()
            .AddSingleton<IRetrievalPolicy, FifoRetrievalPolicy>()
            .AddSingleton<IRetrievalPolicy, FefoRetrievalPolicy>()
            .AddSingleton<IRetrievalPolicy, LifoRetrievalPolicy>()
            .AddSingleton<IRetrievalPolicy, NearestRetrievalPolicy>()
            .AddSingleton<IRetrievalPolicy, LotSpecifiedRetrievalPolicy>()
            .AddSingleton<OrderAllocator>()
            .AddSingleton<TaskReassigner>()
            .AddSingleton<OrderService>()
            .AddSingleton<DashboardService>()
            .AddSingleton<IntegrityService>()
            .AddSingleton<DemoOrderSource>()
            .AddSingleton<AutoOrderGenerator>()
            .AddHostedService<RelocationService>()
            .AddInterfaceHandler<WcsToWmsMessage, WcsMessageHandler>();
}
