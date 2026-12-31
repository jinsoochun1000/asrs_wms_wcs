using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Wms.History;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.App.ViewModels;

/// <param name="Type">null이면 전체.</param>
public sealed record TransactionTypeOption(string Name, StockTransactionType? Type);

public sealed partial class HistoryViewModel(HistoryService service, ISimulationClock clock, ILogger<HistoryViewModel> logger)
    : ScreenViewModel(logger)
{
    private const int DefaultDays = 7;

    public static IReadOnlyList<TransactionTypeOption> TypeOptions { get; } =
    [
        new("전체", null),
        .. Enum.GetValues<StockTransactionType>().Select(t => new TransactionTypeOption(DisplayNames.Of(t), t)),
    ];

    /// <summary>현지 날짜. 그날 0시부터 조회한다.</summary>
    [ObservableProperty]
    public partial DateTime? FromDate { get; set; }

    /// <summary>현지 날짜. 그날이 끝날 때까지 조회한다.</summary>
    [ObservableProperty]
    public partial DateTime? ToDate { get; set; }

    [ObservableProperty]
    public partial string ItemText { get; set; } = "";

    [ObservableProperty]
    public partial TransactionTypeOption SelectedType { get; set; } = TypeOptions[0];

    [ObservableProperty]
    public partial IReadOnlyList<HistoryRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    public override Task ActivateAsync()
    {
        if (FromDate is null || ToDate is null)
        {
            SetDefaultPeriod();
        }

        return SearchAsync();
    }

    [RelayCommand]
    private Task ResetAsync()
    {
        SetDefaultPeriod();
        ItemText = "";
        SelectedType = TypeOptions[0];
        return SearchAsync();
    }

    [RelayCommand]
    private Task SearchAsync() => RunAsync(async () =>
    {
        if (FromDate is not { } from || ToDate is not { } to || from > to)
        {
            ShowWarning("조회 기간을 바르게 입력하세요. 시작일은 종료일보다 늦을 수 없습니다.");
            return;
        }

        var filter = new HistoryFilter(ToUtc(from), ToUtc(to.AddDays(1)), ItemText, SelectedType.Type);
        var result = await InBackground(() => service.SearchAsync(filter));
        Rows = result.Rows;
        Summary = $"{result.TotalCount:N0}건 · 입고 {Count(StockTransactionType.Inbound):N0} · 출고 {Count(StockTransactionType.Outbound):N0} · 재배치 {Count(StockTransactionType.Relocation):N0}";
        if (result.TotalCount > result.Rows.Count)
        {
            ShowWarning($"{result.TotalCount:N0}건 중 최근 {result.Rows.Count:N0}건만 표시하고 집계했습니다. 기간이나 품목을 좁혀 조회하세요.");
        }
    });

    private int Count(StockTransactionType type) => Rows.Count(r => r.TxType == type);

    private void SetDefaultPeriod()
    {
        ToDate = clock.UtcNow.ToLocalTime().Date;
        FromDate = ToDate.Value.AddDays(1 - DefaultDays);
    }

    private static DateTime ToUtc(DateTime localDate) => DateTime.SpecifyKind(localDate.Date, DateTimeKind.Local).ToUniversalTime();
}
