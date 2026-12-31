using System.Collections;
using AsrsDemo.App.Services;
using AsrsDemo.Wms.Stock;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.App.ViewModels;

public sealed partial class StockViewModel(StockService service, IDialogService dialogs, ILogger<StockViewModel> logger)
    : ScreenViewModel(logger)
{
    [ObservableProperty]
    public partial string ItemText { get; set; } = "";

    [ObservableProperty]
    public partial string LotText { get; set; } = "";

    [ObservableProperty]
    public partial string LpnText { get; set; } = "";

    [ObservableProperty]
    public partial string LocationText { get; set; } = "";

    [ObservableProperty]
    public partial bool HoldOnly { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial IReadOnlyList<StockRow> Rows { get; private set; } = [];

    public string Summary =>
        $"{Rows.Count:N0} 파렛트 · 낱개 {Rows.Sum(r => (long)r.Qty):N0} · 보류 {Rows.Count(r => r.HoldFlag):N0} · 만료 {Rows.Count(r => r.IsExpired):N0}";

    public override Task ActivateAsync() => SearchAsync();

    [RelayCommand]
    private Task SearchAsync() => RunAsync(ReloadAsync);

    [RelayCommand]
    private Task ResetAsync()
    {
        ItemText = LotText = LpnText = LocationText = "";
        HoldOnly = false;
        return SearchAsync();
    }

    [RelayCommand]
    private Task HoldAsync(IList? selected) => ChangeHoldAsync(selected, hold: true);

    [RelayCommand]
    private Task ReleaseAsync(IList? selected) => ChangeHoldAsync(selected, hold: false);

    [RelayCommand]
    private async Task ExportAsync()
    {
        var rows = Rows;
        if (rows.Count == 0)
        {
            ShowWarning("내보낼 재고가 없습니다.");
            return;
        }

        if (dialogs.ShowSaveCsv("재고조회.csv") is not { } path)
        {
            return;
        }

        await RunAsync(async () =>
        {
            await InBackground(() => StockCsvWriter.WriteAsync(path, rows));
            ShowSuccess($"조회된 재고 {rows.Count:N0}건을 저장했습니다: {path}");
        });
    }

    private Task ChangeHoldAsync(IList? selected, bool hold) => RunAsync(async () =>
    {
        // 목록을 다시 읽으면 선택이 사라지므로 먼저 복사해 둔다.
        List<string> lpns = [.. (selected ?? Array.Empty<object>()).OfType<StockRow>().Select(r => r.Lpn)];
        if (lpns.Count == 0)
        {
            ShowWarning("목록에서 재고를 먼저 선택하세요.");
            return;
        }

        await InBackground(() => service.SetHoldAsync(lpns, hold));
        await ReloadAsync();
        ShowSuccess($"재고 {lpns.Count:N0}건을 {(hold ? "보류로 설정" : "보류 해제")}했습니다.");
    });

    private async Task ReloadAsync()
    {
        var filter = new StockFilter(ItemText, LotText, LpnText, LocationText, HoldOnly);
        Rows = await InBackground(() => service.SearchAsync(filter));
    }
}
