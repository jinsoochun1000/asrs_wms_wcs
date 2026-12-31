using AsrsDemo.App.Controls;
using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Wcs.Alarms;
using AsrsDemo.Wcs.Operations;
using AsrsDemo.Wms.Dashboard;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.App.ViewModels;

/// <summary>적재율, 금일 입출고, 대기 작업, 알람 수, 시간대별 처리량.</summary>
public sealed partial class DashboardViewModel(
    DashboardService service, IAlarmMonitor alarms, ICraneOperations operations, IReadOnlyList<ICraneDriver> cranes,
    ILogger<DashboardViewModel> logger) : ScreenViewModel(logger), IAutoRefresh
{
    [ObservableProperty]
    public partial DashboardData? Data { get; private set; }

    [ObservableProperty]
    public partial AlarmSummary? Alarms { get; private set; }

    /// <summary>프로그램을 시작한 뒤의 크레인 가동률 평균(0~1).</summary>
    [ObservableProperty]
    public partial double Utilization { get; private set; }

    /// <summary>값이 그대로면 바뀌지 않아 차트를 다시 그리지 않는다.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<HourlyThroughput> Hourly { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<AisleFill> Aisles { get; private set; } = [];

    /// <summary>차트 대신 표로 본다.</summary>
    [ObservableProperty]
    public partial bool IsTableVisible { get; set; }

    public override Task ActivateAsync() => RunAsync(ReloadAsync);

    public Task RefreshAsync() => RefreshQuietlyAsync(ReloadAsync);

    private async Task ReloadAsync()
    {
        var (data, summary) = await InBackground(async () => (await service.GetAsync(), await alarms.GetSummaryAsync()));
        Data = data;
        Alarms = summary;
        Utilization = cranes.Average(c => operations.GetActivity(c.CraneNo).Utilization);
        Hourly = Hourly.SequenceEqual(data.Hourly) ? Hourly : data.Hourly;
        Aisles = Aisles.SequenceEqual(data.Aisles) ? Aisles : data.Aisles;
    }
}
