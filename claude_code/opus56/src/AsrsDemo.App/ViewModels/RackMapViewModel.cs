using System.Globalization;
using AsrsDemo.App.Controls;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Wms.Racks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.App.ViewModels;

/// <summary>랙 한 면.</summary>
public sealed record RackPanel(string Title, string Summary, IReadOnlyList<RackCell> Cells);

public sealed record ColorModeOption(RackColorMode Mode, string Label);

public sealed record DetailLine(string Label, string Value);

public sealed partial class RackMapViewModel(RackService service, ILogger<RackMapViewModel> logger) : ScreenViewModel(logger)
{
    public IReadOnlyList<ColorModeOption> ColorModes { get; } =
        [new(RackColorMode.Status, "상태"), new(RackColorMode.Abc, "ABC"), new(RackColorMode.Age, "재고 경과일")];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Legend))]
    public partial RackColorMode ColorMode { get; set; }

    public IReadOnlyList<RackLegendItem> Legend => RackCellStyle.GetLegend(ColorMode);

    [ObservableProperty]
    public partial IReadOnlyList<RackPanel> Racks { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(CellDetails), nameof(PalletDetails), nameof(HasPallet))]
    [NotifyCanExecuteChangedFor(nameof(BlockCommand), nameof(UnblockCommand))]
    public partial RackCell? SelectedCell { get; set; }

    [ObservableProperty]
    public partial string BlockReason { get; set; } = "";

    public bool HasSelection => SelectedCell is not null;

    public bool HasPallet => SelectedCell?.Pallet is not null;

    public IReadOnlyList<DetailLine> CellDetails => SelectedCell is not { } cell ? [] :
    [
        new("상태", DisplayNames.Of(cell.Status)),
        new("사용금지", cell.IsBlocked ? cell.BlockReason ?? "" : "아님"),
        new("ABC 구역", cell.Zone.ToString()),
        new("허용 중량", $"{cell.MaxWeight:N0} kg"),
        new("허용 높이", cell.HeightClass.ToString()),
    ];

    public IReadOnlyList<DetailLine> PalletDetails => SelectedCell?.Pallet is not { } pallet ? [] :
    [
        new("LPN", pallet.Lpn),
        new("품목", $"{pallet.ItemName} ({pallet.ItemCode})"),
        new("ABC 등급", pallet.AbcClass.ToString()),
        new("로트", pallet.LotNo),
        new("수량", $"{pallet.Qty:N0}"),
        new("중량", $"{pallet.Weight:N1} kg"),
        new("입고일시", pallet.InboundAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
        new("경과일", $"{pallet.AgeDays}일"),
        new("유통기한", pallet.ExpireDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "없음"),
        new("보류", pallet.HoldFlag ? "보류 중" : "아님"),
    ];

    private bool CanBlock => SelectedCell is { IsBlocked: false };

    private bool CanUnblock => SelectedCell is { IsBlocked: true };

    public override Task ActivateAsync() => RefreshAsync();

    [RelayCommand]
    private Task RefreshAsync() => RunAsync(ReloadAsync);

    [RelayCommand(CanExecute = nameof(CanBlock))]
    private Task BlockAsync() => RunAsync(async () =>
    {
        var (code, reason) = (SelectedCell!.LocationCode, BlockReason);
        await InBackground(() => service.BlockAsync(code, reason));
        BlockReason = "";
        await ReloadAsync();
        ShowSuccess($"셀 {code}을(를) 사용금지로 바꿨습니다.");
    });

    [RelayCommand(CanExecute = nameof(CanUnblock))]
    private Task UnblockAsync() => RunAsync(async () =>
    {
        var code = SelectedCell!.LocationCode;
        await InBackground(() => service.UnblockAsync(code));
        await ReloadAsync();
        ShowSuccess($"셀 {code}의 사용금지를 해제했습니다.");
    });

    private async Task ReloadAsync()
    {
        var cells = await InBackground(() => service.GetCellsAsync());
        var selectedCode = SelectedCell?.LocationCode;
        Racks = [.. cells.GroupBy(c => (c.Aisle, c.Side)).Select(g => CreatePanel(g.Key.Aisle, g.Key.Side, [.. g]))];
        SelectedCell = cells.FirstOrDefault(c => c.LocationCode == selectedCode);
    }

    private static RackPanel CreatePanel(int aisle, RackSide side, IReadOnlyList<RackCell> cells)
    {
        var loaded = cells.Count(c => c.Status is LocationStatus.Occupied or LocationStatus.OutReserved);
        var blocked = cells.Count(c => c.IsBlocked);
        return new RackPanel(
            $"{aisle}동 {DisplayNames.Of(side)}",
            $"적재 {loaded:N0}/{cells.Count:N0} ({(double)loaded / cells.Count:P0}) · 사용금지 {blocked:N0}",
            cells);
    }
}
