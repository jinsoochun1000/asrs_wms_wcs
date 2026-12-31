using System.Globalization;
using AsrsDemo.App.Controls;
using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Contracts.Stations;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Wcs.Operations;
using AsrsDemo.Wms.Racks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.App.ViewModels;

/// <summary>크레인을 수동 모드로 바꿔 직접 움직인다. 받아들일 수 없는 조작은 사유를 보여준다.</summary>
public sealed partial class ManualControlViewModel : ScreenViewModel, IAutoRefresh, IStatusRefresh
{
    private readonly ICraneOperations _operations;
    private readonly RackService _rackService;

    public ManualControlViewModel(
        IReadOnlyList<ICraneDriver> drivers,
        IStationDriver stations,
        ICraneOperations operations,
        RackService rackService,
        ILogger<ManualControlViewModel> logger) : base(logger)
    {
        _operations = operations;
        _rackService = rackService;
        Cranes = [.. drivers.Select(d => new CraneMonitor(d, stations, operations))];
        SelectedCrane = Cranes[0];
    }

    public IReadOnlyList<CraneMonitor> Cranes { get; }

    public static IReadOnlyList<RackLegendItem> Legend { get; } = RackCellStyle.GetLegend(RackColorMode.Status);

    [ObservableProperty]
    public partial CraneMonitor SelectedCrane { get; set; }

    [ObservableProperty]
    public partial string BayText { get; set; } = "1";

    [ObservableProperty]
    public partial string LevelText { get; set; } = "1";

    /// <summary>수동 모드에서만 조작 버튼을 쓸 수 있다.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(
        nameof(MoveCommand), nameof(HomeCommand), nameof(LoadCommand), nameof(UnloadCommand), nameof(SwitchToManualCommand))]
    public partial bool IsManual { get; private set; }

    /// <summary>자동 모드이고 수동 전환을 기다리지도 않으면 false.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SwitchToAutoCommand))]
    public partial bool CanSwitchToAuto { get; private set; }

    [ObservableProperty]
    public partial string ModeGuide { get; private set; } = "";

    [ObservableProperty]
    public partial string LastResult { get; private set; } = "";

    private bool IsNotManual => !IsManual;

    public override Task ActivateAsync()
    {
        RefreshStatus();
        return RunAsync(ReloadAsync);
    }

    public Task RefreshAsync() => RefreshQuietlyAsync(ReloadAsync);

    public void RefreshStatus()
    {
        var crane = SelectedCrane;
        crane.Refresh();
        IsManual = crane.Mode == CraneMode.Manual;
        CanSwitchToAuto = crane.Mode != CraneMode.Auto || crane.IsManualPending;
        ModeGuide = crane switch
        {
            { IsManualPending: true } => "하던 작업을 마치면 수동 모드로 바뀝니다. '자동으로 전환'을 누르면 취소됩니다.",
            { Mode: CraneMode.Manual } => "수동 모드입니다. 이 크레인의 대기 작업은 자동으로 되돌릴 때까지 시작하지 않습니다.",
            _ => "수동으로 바꿔야 조작할 수 있습니다.",
        };
        LastResult = crane.LastManualResult ?? "없음";
    }

    [RelayCommand(CanExecute = nameof(IsNotManual))]
    private Task SwitchToManualAsync() => OperateAsync(async craneNo =>
    {
        var isChanged = await _operations.ChangeModeAsync(craneNo, CraneMode.Manual);
        return isChanged ? $"{craneNo}호기를 수동 모드로 바꿨습니다." : $"{craneNo}호기가 하던 작업을 마치면 수동 모드로 바뀝니다.";
    });

    [RelayCommand(CanExecute = nameof(CanSwitchToAuto))]
    private Task SwitchToAutoAsync() => OperateAsync(async craneNo =>
    {
        await _operations.ChangeModeAsync(craneNo, CraneMode.Auto);
        return $"{craneNo}호기는 자동 모드입니다.";
    });

    [RelayCommand(CanExecute = nameof(IsManual))]
    private Task MoveAsync()
    {
        var (bayText, levelText) = (BayText, LevelText);
        return OperateAsync(async craneNo =>
        {
            var (bay, level) = (Parse("칸", bayText), Parse("층", levelText));
            await _operations.MoveManuallyAsync(craneNo, bay, level);
            return $"{craneNo}호기에 {bay}칸 {level}층 이동을 지시했습니다.";
        });
    }

    [RelayCommand(CanExecute = nameof(IsManual))]
    private Task HomeAsync() => OperateAsync(async craneNo =>
    {
        await _operations.MoveManuallyAsync(craneNo, (int)CranePosition.Station.Bay, (int)CranePosition.Station.Level);
        return $"{craneNo}호기에 홈 복귀를 지시했습니다.";
    });

    [RelayCommand(CanExecute = nameof(IsManual))]
    private Task LoadAsync(RackSide side) => HandleCargoAsync(CraneCommandType.Load, side, "적재");

    [RelayCommand(CanExecute = nameof(IsManual))]
    private Task UnloadAsync(RackSide side) => HandleCargoAsync(CraneCommandType.Unload, side, "하역");

    private Task HandleCargoAsync(CraneCommandType type, RackSide side, string name) => OperateAsync(async craneNo =>
    {
        await _operations.HandleCargoManuallyAsync(craneNo, type, side);
        return $"{craneNo}호기에 {DisplayNames.Of(side)} {name}를 지시했습니다.";
    });

    private Task OperateAsync(Func<int, Task<string>> operate) => RunAsync(async () =>
    {
        var craneNo = SelectedCrane.CraneNo;
        var message = await InBackground(() => operate(craneNo));
        RefreshStatus();
        ShowSuccess(message);
    });

    partial void OnSelectedCraneChanged(CraneMonitor value) => RefreshStatus();

    private async Task ReloadAsync()
    {
        var cells = await InBackground(() => _rackService.GetCellsAsync());
        foreach (var crane in Cranes)
        {
            crane.UpdateCells(cells);
        }
    }

    private static int Parse(string name, string text) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var number)
            ? number
            : throw new BusinessRuleException($"{name}: 정수를 입력하세요.");
}
