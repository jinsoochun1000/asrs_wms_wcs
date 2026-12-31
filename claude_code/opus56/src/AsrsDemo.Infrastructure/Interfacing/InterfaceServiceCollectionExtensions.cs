using AsrsDemo.Domain.Interfacing;
using Microsoft.Extensions.DependencyInjection;

namespace AsrsDemo.Infrastructure.Interfacing;

public static class InterfaceServiceCollectionExtensions
{
    /// <summary>인터페이스 테이블을 주기적으로 처리하는 서비스와 조회 서비스.</summary>
    public static IServiceCollection AddInterfaceServices(this IServiceCollection services) =>
        services.AddSingleton<InterfaceMonitorService>().AddHostedService<InterfacePollingService>();

    public static IServiceCollection AddInterfaceHandler<TMessage, THandler>(this IServiceCollection services)
        where TMessage : InterfaceMessage
        where THandler : class, IInterfaceHandler<TMessage> =>
        services
            .AddSingleton<IInterfaceHandler<TMessage>, THandler>()
            .AddSingleton<IInterfacePump, InterfacePump<TMessage>>();
}
