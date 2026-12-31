using AsrsDemo.App.Controls;
using AsrsDemo.App.Services;
using AsrsDemo.Infrastructure.Settings;
using AsrsDemo.Wms.Demo;
using AsrsDemo.Wms.Integrity;
using AsrsDemo.Wms.Orders;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.App.ViewModels;

/// <summary>시나리오 실행, 자동 오더 생성, 이상 주입, 무결성 검사, 데이터 초기화.</summary>
public sealed partial class DemoControlViewModel(
    ScenarioRunner runner,
    AutoOrderGenerator generator,
    OrderService orders,
    SettingsService settings,
    IntegrityService integrity,
    FaultInjectionViewModel faultInjection,
    IDialogService dialogs,
    IApplicationRestarter restarter,
    ILogger<DemoControlViewModel> logger) : ScreenViewModel(logger), IAutoRefresh
{
    public static IReadOnlyList<Scenario> Scenarios => ScenarioRunner.Scenarios;

    public FaultInjectionViewModel FaultInjection => faultInjection;

    [ObservableProperty]
    public partial string OrdersPerHourText { get; set; } = NumberText.Format(AutoOrderSettings.Default.OrdersPerHour);

    /// <summary>입고 비율(%).</summary>
    [ObservableProperty]
    public partial string InboundPercentText { get; set; } = NumberText.Format(AutoOrderSettings.Default.InboundRatio * 100);

    [ObservableProperty]
    public partial string RatioAText { get; set; } = NumberText.Format(AbcRatio.Default.A);

    [ObservableProperty]
    public partial string RatioBText { get; set; } = NumberText.Format(AbcRatio.Default.B);

    [ObservableProperty]
    public partial string RatioCText { get; set; } = NumberText.Format(AbcRatio.Default.C);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopAutoOrdersCommand))]
    public partial bool IsGenerating { get; private set; }

    [ObservableProperty]
    public partial string AutoOrderText { get; private set; } = "";

    [ObservableProperty]
    public partial string ScenarioTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string ScenarioProgress { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<ScenarioLogEntry> ScenarioLog { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<IntegrityCheck> IntegrityChecks { get; private set; } = [];

    public override Task ActivateAsync() => RunAsync(ReloadAsync);

    public Task RefreshAsync() => RefreshQuietlyAsync(ReloadAsync);

    [RelayCommand]
    private Task RunScenarioAsync(Scenario scenario) => RunAsync(async () =>
    {
        await InBackground(() => runner.StartAsync(scenario));
        await ReloadAsync();
        ShowSuccess($"{scenario.Code} {scenario.Name} 시나리오를 시작했습니다. {scenario.WhatToSee}");
    });

    [RelayCommand]
    private Task StartAutoOrdersAsync() => RunAsync(async () =>
    {
        generator.Start(new AutoOrderSettings(
            NumberText.ParseInteger(OrdersPerHourText, "시간당 건수"),
            NumberText.Parse(InboundPercentText, "입고 비율") / 100,
            new AbcRatio(NumberText.Parse(RatioAText, "A 비율"), NumberText.Parse(RatioBText, "B 비율"), NumberText.Parse(RatioCText, "C 비율"))));
        await ReloadAsync();
        ShowSuccess("자동 오더 생성을 시작했습니다. 중지할 때까지 시뮬레이션 시간에 맞춰 계속 등록합니다.");
    });

    [RelayCommand(CanExecute = nameof(IsGenerating))]
    private Task StopAutoOrdersAsync() => RunAsync(async () =>
    {
        generator.Stop();
        await ReloadAsync();
        ShowSuccess("자동 오더 생성을 중지했습니다. 이미 등록한 오더는 계속 처리합니다.");
    });

    [RelayCommand]
    private Task CheckIntegrityAsync() => RunAsync(async () =>
    {
        IntegrityChecks = await InBackground(() => integrity.CheckAsync());
        if (IntegrityChecks.Count(c => !c.IsPassed) is > 0 and var failed)
        {
            ShowWarning($"무결성 검사에서 {failed}개 항목이 맞지 않습니다. 아래 내용을 확인하세요.");
        }
        else
        {
            ShowSuccess("무결성 검사를 모두 통과했습니다.");
        }
    });

    [RelayCommand]
    private Task ResetDataAsync() => RunAsync(async () =>
    {
        if (!dialogs.Confirm(
            "모든 데이터를 처음 상태로 되돌립니다.\n\n현재 재고, 오더, 작업, 이력, 알람, 등록한 품목이 모두 지워지고 초기 데이터로 바뀝니다. "
            + "되돌릴 수 없습니다.\n설정은 유지하며, 끝나면 프로그램을 다시 시작합니다.\n\n계속할까요?"))
        {
            return;
        }

        generator.Stop();
        await InBackground(() => settings.ResetDataAsync());
        restarter.Restart();
    });

    private async Task ReloadAsync()
    {
        var status = generator.Status;
        IsGenerating = status.IsRunning;
        AutoOrderText = status is { IsRunning: false, Registered: 0, Skipped: 0 }
            ? "중지됨"
            : $"{(status.IsRunning ? "생성 중" : "중지됨")} · 등록 {status.Registered:N0}건 · 재고나 빈 셀이 없어 건너뜀 {status.Skipped:N0}건"
                + (status.LastOrderNo is { } last ? $" · 마지막 {last}" : "");

        if (runner.Current is not { } run)
        {
            ScenarioTitle = "아직 실행한 시나리오가 없습니다.";
            return;
        }

        var progress = await InBackground(() => orders.GetProgressAsync(run.OrderNos));
        ScenarioTitle = $"{run.Scenario.Code} {run.Scenario.Name}";
        ScenarioProgress = $"오더 {run.OrderNos.Count:N0}건 · 파렛트 {progress.CompletedQty:N0}/{progress.PalletQty:N0} 완료"
            + (progress.PalletQty > progress.AllocatedQty ? $" · 부족 {progress.PalletQty - progress.AllocatedQty:N0}" : "")
            + (run.IsRunning ? " · 다음 단계 대기 중" : "");
        if (!ScenarioLog.SequenceEqual(run.Log))
        {
            ScenarioLog = run.Log;
        }
    }
}
