using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Wcs.Alarms;
using AsrsDemo.Wcs.Dispatching;
using AsrsDemo.Wcs.Execution;
using AsrsDemo.Wcs.Interfacing;
using AsrsDemo.Wcs.Operations;
using AsrsDemo.Wcs.Tasks;
using Microsoft.Extensions.DependencyInjection;

namespace AsrsDemo.Wcs;

public static class WcsServiceCollectionExtensions
{
    public static IServiceCollection AddAsrsWcs(this IServiceCollection services) =>
        services
            .AddInterfaceHandler<WmsToWcsMessage, WmsMessageHandler>()
            .AddSingleton<IDispatchPolicy, PriorityDispatchPolicy>()
            .AddSingleton<CraneFleet>()
            .AddSingleton<ICraneOperations, CraneOperations>()
            .AddSingleton<TaskQueueService>()
            .AddSingleton<AlarmService>()
            .AddSingleton<IAlarmMonitor>(sp => sp.GetRequiredService<AlarmService>())
            .AddHostedService<WcsEngine>();
}
