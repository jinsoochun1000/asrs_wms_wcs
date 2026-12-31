using AsrsDemo.App.Navigation;
using AsrsDemo.App.Services;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Wcs.Alarms;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AsrsDemo.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly IScreenFactory _screenFactory;
    private readonly IThemeService _themeService;
    private readonly ILogger<MainViewModel> _logger;

    public MainViewModel(
        StatusBarViewModel statusBar,
        IOptions<WarehouseLayout> layout,
        IScreenFactory screenFactory,
        IThemeService themeService,
        ILogger<MainViewModel> logger)
    {
        _screenFactory = screenFactory;
        _themeService = themeService;
        _logger = logger;
        StatusBar = statusBar;

        var w = layout.Value;
        LayoutSummary = $"{w.Aisles}동 × {w.Sides}면 × {w.Bays}칸 × {w.Levels}층 × {w.Depths}단 = {w.TotalCells:N0}셀";

        SelectedScreen = Screens[0];
    }

    public IReadOnlyList<ScreenDefinition> Screens { get; } = ScreenCatalog.All;

    public StatusBarViewModel StatusBar { get; }

    public string LayoutSummary { get; }

    public string ThemeButtonText => _themeService.IsDark ? "라이트 테마" : "다크 테마";

    [ObservableProperty]
    public partial ScreenDefinition SelectedScreen { get; set; }

    [ObservableProperty]
    public partial object? CurrentPage { get; private set; }

    /// <summary>지난 실행에서 끝내지 못한 작업이 있으면 작업자가 바로 처리하도록 알람 화면부터 연다.</summary>
    public async Task ShowStoppedTasksAsync(IAlarmMonitor alarms)
    {
        if ((await Task.Run(() => alarms.GetSummaryAsync())).StoppedTasks > 0)
        {
            SelectedScreen = Screens.Single(s => s.ViewModelType == typeof(AlarmViewModel));
        }
    }

    partial void OnSelectedScreenChanged(ScreenDefinition value)
    {
        var page = _screenFactory.Create(value);
        CurrentPage = page;
        if (page is ScreenViewModel screen)
        {
            // 조회 실패는 ScreenViewModel이 화면에 표시하므로 기다리지 않는다.
            _ = screen.ActivateAsync();
        }

        _logger.LogInformation("화면 전환: {ScreenNumber} {ScreenTitle}", value.Number, value.Title);
    }

    [RelayCommand]
    private void ToggleTheme()
    {
        _themeService.Toggle();
        OnPropertyChanged(nameof(ThemeButtonText));
    }
}
