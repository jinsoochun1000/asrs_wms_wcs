using System.IO;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SmartWmsWcs.Application.Services;
using SmartWmsWcs.Domain.Entities;
using SmartWmsWcs.Domain.Interfaces;
using SmartWmsWcs.Infrastructure.Persistence;
using SmartWmsWcs.Infrastructure.Repositories;
using SmartWmsWcs.Presentation.ViewModels;

namespace SmartWmsWcs.Presentation;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _serviceProvider;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        string dataDir = Path.Combine(AppContext.BaseDirectory, "data");
        Directory.CreateDirectory(dataDir);
        string dbPath = Path.Combine(dataDir, "smart_wms_wcs.db");

        var services = new ServiceCollection();
        services.AddSingleton(new WarehouseConfig());
        services.AddDbContextFactory<WmsDbContext>(opt =>
            opt.UseSqlite($"Data Source={dbPath};Cache=Shared"));

        services.AddSingleton<DatabaseInitializer>();
        services.AddSingleton<IWmsRepository, WmsRepository>();
        services.AddSingleton<ILogWriter, SqliteLogWriter>();
        services.AddSingleton<WarehouseStateStore>();
        services.AddSingleton<WmsService>();
        services.AddSingleton<WcsSimulationEngine>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();

        _serviceProvider = services.BuildServiceProvider();

        // DB 초기화/시딩 및 미완료 상태 복구
        var initializer = _serviceProvider.GetRequiredService<DatabaseInitializer>();
        await initializer.InitializeAndSeedAsync();

        var store = _serviceProvider.GetRequiredService<WarehouseStateStore>();
        await store.LoadFromDatabaseAsync();

        var engine = _serviceProvider.GetRequiredService<WcsSimulationEngine>();
        engine.RecoverStateAfterRestart();

        var window = _serviceProvider.GetRequiredService<MainWindow>();
        var vm = _serviceProvider.GetRequiredService<MainViewModel>();
        window.DataContext = vm;
        window.Show();

        await vm.InitializeAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _serviceProvider?.Dispose();
        base.OnExit(e);
    }
}
