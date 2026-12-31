using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Contracts.Stations;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Warehouse;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AsrsDemo.Simulator;

public static class SimulatorServiceCollectionExtensions
{
    /// <summary>시뮬레이션 시계와 동마다 한 대씩의 가상 크레인을 등록한다.</summary>
    public static IServiceCollection AddAsrsSimulator(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<SimulationClock>();
        services.AddSingleton<ISimulationClock>(sp => sp.GetRequiredService<SimulationClock>());
        services.AddSingleton<ISimulationControl>(sp => sp.GetRequiredService<SimulationClock>());
        services.AddHostedService<SimulationClockService>();

        services.AddSingleton(sp => new VirtualWarehouse(sp.GetRequiredService<IOptions<WarehouseLayout>>().Value));
        services.AddSingleton<IStationDriver>(sp => new VirtualStations(
            sp.GetRequiredService<IOptions<WarehouseLayout>>().Value,
            sp.GetRequiredService<VirtualWarehouse>(),
            sp.GetRequiredService<ISimulationClock>()));
        services.AddSingleton<IReadOnlyList<ICraneDriver>>(sp =>
        {
            var layout = sp.GetRequiredService<IOptions<WarehouseLayout>>().Value;
            var spec = sp.GetRequiredService<IOptions<CraneSpec>>().Value;
            return
            [
                .. Enumerable.Range(1, layout.Aisles).Select(no => new VirtualCrane(
                    no, spec, layout, sp.GetRequiredService<VirtualWarehouse>(), sp.GetRequiredService<ISimulationClock>())),
            ];
        });
        services.AddSingleton<VirtualField>();
        services.AddSingleton<IFieldHandling>(sp => sp.GetRequiredService<VirtualField>());
        services.AddSingleton<IFaultInjector>(sp => sp.GetRequiredService<VirtualField>());
        return services;
    }
}
