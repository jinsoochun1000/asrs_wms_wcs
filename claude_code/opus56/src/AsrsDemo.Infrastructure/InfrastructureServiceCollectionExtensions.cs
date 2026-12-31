using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Infrastructure.Logging;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Infrastructure.Seeding;
using AsrsDemo.Infrastructure.Settings;
using AsrsDemo.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Serilog;

namespace AsrsDemo.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>
    /// 파일 경로, 로그, DB, 설정을 등록한다. 전역 <see cref="Log.Logger"/>도 함께 설정한다.
    /// DB에 저장된 설정을 읽어야 하므로 이 시점에 DB 파일을 만들고 마이그레이션한다. UI 스레드에서 호출하지 않는다.
    /// </summary>
    public static IServiceCollection AddAsrsInfrastructure(this IServiceCollection services, IConfigurationManager configuration)
    {
        var paths = new AppPaths(configuration["Storage:DataDirectory"]);
        services.AddSingleton(paths);

        var loggingOptions = configuration.GetSection("Logging").Get<LoggingOptions>() ?? new LoggingOptions();
        Log.Logger = AsrsLogger.Create(paths, loggingOptions);
        services.AddSerilog();

        AsrsDatabase.Migrate(paths);
        configuration.AddSystemSettings(paths);
        services.AddPooledDbContextFactory<AsrsDbContext>(builder => AsrsDatabase.Configure(builder, paths));

        services.AddValidatedOptions<WarehouseLayout, WarehouseLayoutValidator>(configuration, "Warehouse");
        services.AddValidatedOptions<CraneSpec, CraneSpecValidator>(configuration, "Crane");
        services.AddValidatedOptions<DemoDataOptions, DemoDataOptionsValidator>(configuration, "DemoData");
        services.AddSingleton<DatabaseSeeder>();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<SimulationTimeSaver>();
        services.AddHostedService(sp => sp.GetRequiredService<SimulationTimeSaver>());
        services.AddInterfaceServices();

        return services;
    }

    private static void AddValidatedOptions<TOptions, TValidator>(
        this IServiceCollection services, IConfiguration configuration, string section)
        where TOptions : class
        where TValidator : class, IValidateOptions<TOptions>
    {
        services.AddOptions<TOptions>().Bind(configuration.GetSection(section)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<TOptions>, TValidator>();
    }
}
