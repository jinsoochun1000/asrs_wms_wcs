using System.Windows;
using System.Windows.Threading;
using AsrsDemo.App.Navigation;
using AsrsDemo.App.Services;
using AsrsDemo.App.ViewModels;
using AsrsDemo.App.Views;
using AsrsDemo.Infrastructure;
using AsrsDemo.Infrastructure.Seeding;
using AsrsDemo.Simulator;
using AsrsDemo.Wcs;
using AsrsDemo.Wcs.Alarms;
using AsrsDemo.Wms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace AsrsDemo.App;

public partial class App : Application
{
    private const string AppTitle = "자동창고 WMS·WCS 데모";

    private IHost? _host;

    private async void OnStartup(object sender, StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        try
        {
            // DB 생성과 초기 데이터 저장이 화면 스레드를 막지 않게 한다.
            _host = await Task.Run(() => StartHostAsync(e.Args));

            MainWindow = _host.Services.GetRequiredService<MainWindow>();
            MainWindow.Show();
            await _host.Services.GetRequiredService<MainViewModel>()
                .ShowStoppedTasksAsync(_host.Services.GetRequiredService<IAlarmMonitor>());
            Log.Information("프로그램 시작 완료");
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "프로그램을 시작하지 못했습니다");
            ShowError($"프로그램을 시작하지 못했습니다.\n\n{ex.Message}");
            Shutdown(1);
        }
    }

    private static async Task<IHost> StartHostAsync(string[] args)
    {
        var host = BuildHost(args);
        try
        {
            await host.Services.GetRequiredService<DatabaseSeeder>().SeedIfEmptyAsync(CancellationToken.None);
            await host.Services.GetRequiredService<SimulationInitializer>().InitializeAsync(CancellationToken.None);
            await host.StartAsync();
            return host;
        }
        catch
        {
            host.Dispose();
            throw;
        }
    }

    private static IHost BuildHost(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args,
            // 바로가기 등 다른 폴더에서 실행해도 appsettings.json을 찾도록 실행 파일 위치를 기준으로 한다.
            ContentRootPath = AppContext.BaseDirectory,
        });

        builder.Services.AddAsrsInfrastructure(builder.Configuration);
        builder.Services.AddAsrsSimulator();
        // 인터페이스는 등록한 순서로 처리한다. WCS 응답이 같은 주기에 WMS에 전달되도록 WCS를 먼저 둔다.
        builder.Services.AddAsrsWcs();
        builder.Services.AddAsrsWms();
        builder.Services.AddSingleton<SimulationInitializer>();
        builder.Services.AddSingleton<IDialogService, DialogService>();
        builder.Services.AddSingleton<IApplicationRestarter>(new ApplicationRestarter(args));
        builder.Services.AddSingleton<IScreenFactory, ScreenFactory>();
        builder.Services.AddSingleton<IThemeService, WpfUiThemeService>();
        builder.Services.AddSingleton<ScenarioRunner>();
        builder.Services.AddSingleton<PolicyComparison>();
        builder.Services.AddSingleton<FaultInjectionViewModel>();
        builder.Services.AddSingleton<StatusBarViewModel>();
        builder.Services.AddSingleton<MainViewModel>();
        foreach (var type in ScreenCatalog.All.Select(s => s.ViewModelType))
        {
            builder.Services.AddSingleton(type);
        }

        builder.Services.AddSingleton<MainWindow>();

        return builder.Build();
    }

    private void OnExit(object sender, ExitEventArgs e)
    {
        ApplicationRestarter? restarter = null;
        try
        {
            if (_host is { } host)
            {
                restarter = host.Services.GetRequiredService<IApplicationRestarter>() as ApplicationRestarter;
                // Exit 이벤트는 await를 기다려 주지 않으므로 UI 컨텍스트 밖에서 실행하고 끝날 때까지 대기한다.
                Task.Run(() => host.StopAsync()).GetAwaiter().GetResult();
                host.Dispose();
            }

            Log.Information("프로그램 종료 (코드 {ExitCode})", e.ApplicationExitCode);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "종료 처리 중 오류가 발생했습니다");
        }
        finally
        {
            Log.CloseAndFlush();
        }

        // DB와 로그 파일을 모두 놓은 다음에 새로 시작해야 두 프로그램이 겹치지 않는다.
        restarter?.StartIfRequested();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception, "화면 처리 중 예외가 발생했습니다");
        ShowError($"처리 중 오류가 발생했습니다. 자세한 내용은 로그를 확인하세요.\n\n{e.Exception.Message}");
        e.Handled = true;
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        Log.Fatal(e.ExceptionObject as Exception, "처리되지 않은 예외로 프로그램이 종료됩니다");
        Log.CloseAndFlush();
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Log.Error(e.Exception, "백그라운드 작업에서 예외가 발생했습니다");
        e.SetObserved();
    }

    private static void ShowError(string message) =>
        MessageBox.Show(message, AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);
}
