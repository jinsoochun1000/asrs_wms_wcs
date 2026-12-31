using System.Globalization;
using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Wcs.Alarms;
using AsrsDemo.Wcs.Operations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.App.ViewModels;

public enum CraneLamp
{
    Idle,
    Running,
    Stopped,
    Offline,
}

/// <summary>상단 상태바.</summary>
public sealed partial class StatusBarViewModel : ObservableObject
{
    private readonly ISimulationClock _clock;
    private readonly ISimulationControl _control;
    private readonly ICraneOperations _operations;
    private readonly IAlarmMonitor _alarms;
    private readonly ILogger<StatusBarViewModel> _logger;
    private bool _isRefreshingAlarms;
    private bool _hasAlarmRefreshFailed;

    public StatusBarViewModel(
        IReadOnlyList<ICraneDriver> cranes,
        ISimulationClock clock,
        ISimulationControl control,
        ICraneOperations operations,
        IAlarmMonitor alarms,
        ILogger<StatusBarViewModel> logger)
    {
        _operations = operations;
        _alarms = alarms;
        _logger = logger;
        _clock = clock;
        _control = control;
        Cranes = [.. cranes.Select(c => new CraneIndicator(c, operations))];
        Speeds = [.. ISimulationControl.Speeds.Select(s => new SpeedOption(s))];
        SimulationTime = "";
        PauseText = "";
        AlarmText = "없음";
        EmergencyText = "";
        Refresh();
    }

    public IReadOnlyList<CraneIndicator> Cranes { get; }

    public IReadOnlyList<SpeedOption> Speeds { get; }

    [ObservableProperty]
    public partial string SimulationTime { get; private set; }

    [ObservableProperty]
    public partial bool IsPaused { get; private set; }

    [ObservableProperty]
    public partial string PauseText { get; private set; }

    /// <summary>미확인 알람과 조치를 기다리는 작업 수.</summary>
    [ObservableProperty]
    public partial string AlarmText { get; private set; }

    [ObservableProperty]
    public partial bool HasAlarm { get; private set; }

    [ObservableProperty]
    public partial bool IsEmergencyStopped { get; private set; }

    [ObservableProperty]
    public partial string EmergencyText { get; private set; }

    /// <summary>화면 타이머가 주기적으로 호출한다.</summary>
    public void Refresh()
    {
        SimulationTime = _clock.UtcNow.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        IsPaused = _control.IsPaused;
        PauseText = IsPaused ? "재개" : "일시정지";
        IsEmergencyStopped = _operations.IsEmergencyStopped;
        EmergencyText = IsEmergencyStopped ? "비상정지 해제" : "비상정지";
        foreach (var option in Speeds)
        {
            option.IsSelected = option.Speed == _control.Speed;
        }

        foreach (var crane in Cranes)
        {
            crane.Refresh();
        }
    }

    /// <summary>화면 타이머가 1초마다 호출한다. DB를 읽으므로 화면 스레드 밖에서 조회한다.</summary>
    public async Task RefreshAlarmsAsync()
    {
        if (_isRefreshingAlarms)
        {
            return;
        }

        _isRefreshingAlarms = true;
        try
        {
            var summary = await Task.Run(() => _alarms.GetSummaryAsync());
            HasAlarm = summary is not { Unacknowledged: 0, StoppedTasks: 0 };
            AlarmText = summary.StoppedTasks == 0
                ? summary.Unacknowledged == 0 ? "없음" : $"{summary.Unacknowledged:N0}건"
                : $"{summary.Unacknowledged:N0}건 · 멈춘 작업 {summary.StoppedTasks:N0}";
            _hasAlarmRefreshFailed = false;
        }
        catch (Exception ex)
        {
            // 알람이 없는 것으로 오해하지 않게 하고, 같은 오류는 처음 한 번만 기록한다.
            AlarmText = "조회 실패";
            if (!_hasAlarmRefreshFailed)
            {
                _logger.LogError(ex, "알람 수를 조회하지 못했습니다");
            }

            _hasAlarmRefreshFailed = true;
        }
        finally
        {
            _isRefreshingAlarms = false;
        }
    }

    /// <summary>누르면 확인을 묻지 않고 바로 멈춘다. 해제해도 크레인은 리셋하기 전까지 움직이지 않는다.</summary>
    [RelayCommand]
    private async Task ToggleEmergencyStopAsync()
    {
        try
        {
            await Task.Run(() => IsEmergencyStopped ? _operations.ReleaseEmergencyStopAsync() : _operations.EmergencyStopAsync());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "비상정지 처리 내용을 저장하지 못했습니다");
        }

        Refresh();
        await RefreshAlarmsAsync();
    }

    [RelayCommand]
    private void SetSpeed(SpeedOption option)
    {
        _control.SetSpeed(option.Speed);
        Refresh();
    }

    [RelayCommand]
    private void TogglePause()
    {
        if (_control.IsPaused)
        {
            _control.Resume();
        }
        else
        {
            _control.Pause();
        }

        Refresh();
    }
}

public sealed partial class SpeedOption(int speed) : ObservableObject
{
    public int Speed { get; } = speed;

    public string Label => $"×{Speed}";

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

public sealed partial class CraneIndicator : ObservableObject
{
    private readonly ICraneDriver _driver;
    private readonly ICraneOperations _operations;

    public CraneIndicator(ICraneDriver driver, ICraneOperations operations)
    {
        _operations = operations;
        _driver = driver;
        StatusText = "";
        Refresh();
    }

    public string Name => $"{_driver.CraneNo}호기";

    [ObservableProperty]
    public partial string StatusText { get; private set; }

    [ObservableProperty]
    public partial CraneLamp Lamp { get; private set; }

    public void Refresh()
    {
        var status = _driver.GetStatus();
        if (_operations.GetActivity(_driver.CraneNo).IsOffline)
        {
            (StatusText, Lamp) = (DisplayNames.Of(CraneMode.Offline), CraneLamp.Offline);
            return;
        }

        StatusText = status.Mode == CraneMode.Auto
            ? DisplayNames.Of(status.State)
            : $"{DisplayNames.Of(status.State)} ({DisplayNames.Of(status.Mode)})";
        Lamp = status switch
        {
            { State: CraneState.Fault or CraneState.EStop } => CraneLamp.Stopped,
            { Mode: CraneMode.Offline } => CraneLamp.Offline,
            { State: CraneState.Idle } => CraneLamp.Idle,
            _ => CraneLamp.Running,
        };
    }
}
