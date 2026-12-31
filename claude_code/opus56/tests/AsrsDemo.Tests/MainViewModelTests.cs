using AsrsDemo.App.Navigation;
using AsrsDemo.App.Services;
using AsrsDemo.App.ViewModels;
using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Simulator;
using AsrsDemo.Wcs.Alarms;
using AsrsDemo.Wcs.Operations;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AsrsDemo.Tests;

public class MainViewModelTests
{
    [Fact]
    public void Catalog_contains_all_15_screens_in_order() =>
        Assert.Equal(Enumerable.Range(1, 15), ScreenCatalog.All.Select(s => s.Number));

    [Fact]
    public void Dashboard_is_shown_first()
    {
        var viewModel = Create(new WarehouseLayout());

        Assert.Equal("대시보드", viewModel.SelectedScreen.Title);
        Assert.Equal(viewModel.SelectedScreen, viewModel.CurrentPage);
    }

    [Fact]
    public void Selecting_a_menu_item_changes_the_page()
    {
        var viewModel = Create(new WarehouseLayout());
        var alarm = viewModel.Screens.Single(s => s.Title == "알람");

        viewModel.SelectedScreen = alarm;

        Assert.Equal(alarm, viewModel.CurrentPage);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void Crane_indicators_follow_the_configured_aisle_count(int aisles) =>
        Assert.Equal(aisles, Create(new WarehouseLayout { Aisles = aisles }).StatusBar.Cranes.Count);

    [Fact]
    public void Toggling_theme_updates_the_button_text()
    {
        var viewModel = Create(new WarehouseLayout());
        var changed = new List<string?>();
        viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        viewModel.ToggleThemeCommand.Execute(null);

        Assert.Equal("다크 테마", viewModel.ThemeButtonText);
        Assert.Contains(nameof(MainViewModel.ThemeButtonText), changed);
    }

    [Fact]
    public void Status_bar_controls_speed_and_pause()
    {
        var statusBar = Create(new WarehouseLayout()).StatusBar;

        statusBar.SetSpeedCommand.Execute(statusBar.Speeds[2]);
        statusBar.TogglePauseCommand.Execute(null);

        Assert.Equal(20, statusBar.Speeds.Single(s => s.IsSelected).Speed);
        Assert.Equal((true, "재개"), (statusBar.IsPaused, statusBar.PauseText));
        statusBar.TogglePauseCommand.Execute(null);
        Assert.False(statusBar.IsPaused);
    }

    [Fact]
    public async Task Status_bar_shows_alarms_and_toggles_the_emergency_stop()
    {
        var statusBar = Create(new WarehouseLayout()).StatusBar;

        await statusBar.ToggleEmergencyStopCommand.ExecuteAsync(null);
        Assert.Equal((true, "비상정지 해제"), (statusBar.IsEmergencyStopped, statusBar.EmergencyText));
        Assert.Equal((true, "2건 · 멈춘 작업 1"), (statusBar.HasAlarm, statusBar.AlarmText));
        await statusBar.ToggleEmergencyStopCommand.ExecuteAsync(null);
        Assert.False(statusBar.IsEmergencyStopped);
    }

    [Fact]
    public async Task Alarm_screen_opens_first_when_a_task_was_interrupted()
    {
        var viewModel = Create(new WarehouseLayout());

        await viewModel.ShowStoppedTasksAsync(new FakeAlarms());

        Assert.Equal("알람", viewModel.SelectedScreen.Title);
    }

    private static MainViewModel Create(WarehouseLayout layout)
    {
        var options = Options.Create(layout);
        var clock = new SimulationClock(TimeProvider.System, NullLogger<SimulationClock>.Instance);
        var warehouse = new VirtualWarehouse(layout);
        ICraneDriver[] cranes =
            [.. Enumerable.Range(1, layout.Aisles).Select(no => new VirtualCrane(no, new CraneSpec(), layout, warehouse, clock))];
        return new MainViewModel(
            new StatusBarViewModel(cranes, clock, clock, new FakeOperations(), new FakeAlarms(), NullLogger<StatusBarViewModel>.Instance), options, new FakeScreenFactory(), new FakeThemeService(), NullLogger<MainViewModel>.Instance);
    }

    private sealed class FakeAlarms : IAlarmMonitor
    {
        public Task<AlarmSummary> GetSummaryAsync(CancellationToken ct = default) => Task.FromResult(new AlarmSummary(2, 1));
    }

    private sealed class FakeOperations : ICraneOperations
    {
        public bool IsEmergencyStopped { get; private set; }

        public CraneActivity GetActivity(int craneNo) => new(null, null, null, 0, false, null, IsOffline: false);

        public Task EmergencyStopAsync()
        {
            IsEmergencyStopped = true;
            return Task.CompletedTask;
        }

        public Task ReleaseEmergencyStopAsync()
        {
            IsEmergencyStopped = false;
            return Task.CompletedTask;
        }

        public Task<bool> ChangeModeAsync(int craneNo, CraneMode mode) => throw new NotSupportedException();

        public Task MoveManuallyAsync(int craneNo, int bay, int level) => throw new NotSupportedException();

        public Task HandleCargoManuallyAsync(int craneNo, CraneCommandType type, RackSide side) => throw new NotSupportedException();

        public Task ResetAsync(int craneNo) => throw new NotSupportedException();

        public Task RecoverTaskAsync(int craneNo, string taskNo, TaskRecovery recovery) => throw new NotSupportedException();
    }

    private sealed class FakeScreenFactory : IScreenFactory
    {
        public object Create(ScreenDefinition screen) => screen;
    }

    private sealed class FakeThemeService : IThemeService
    {
        public bool IsDark { get; private set; } = true;

        public void Toggle() => IsDark = !IsDark;
    }
}
