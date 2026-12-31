using AsrsDemo.App.Controls;
using AsrsDemo.App.Services;
using AsrsDemo.Domain.Policies;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.App.ViewModels;

/// <summary>비교할 정책 한 줄.</summary>
public sealed partial class PolicyVariantEditor(string name, PutawayPolicyType putaway, bool isIncluded) : ObservableObject
{
    public string Name => name;

    [ObservableProperty]
    public partial bool IsIncluded { get; set; } = isIncluded;

    [ObservableProperty]
    public partial PutawayPolicyType Putaway { get; set; } = putaway;

    [ObservableProperty]
    public partial RetrievalPolicyType Retrieval { get; set; } = RetrievalPolicyType.Fifo;

    [ObservableProperty]
    public partial bool DualCommand { get; set; } = true;

    [ObservableProperty]
    public partial bool Relocation { get; set; }

    public PolicyVariant ToVariant() => new(name, Putaway, Retrieval, DualCommand, Relocation);
}

/// <summary>결과 표의 한 줄. 비교한 정책 중 가장 좋은 값에는 ★을 붙인다.</summary>
public sealed record ComparisonRow(
    string Name, string Policy, string PalletsPerHour, string AverageLeadTime, string Percentile95LeadTime, string Utilization,
    string Distance, string DualCommandRatio, string FillRate, string Processed, string Duration, string Integrity);

public sealed record KpiChart(string Title, IReadOnlyList<KpiBar> Bars);

/// <summary>같은 재고와 같은 오더로 정책을 비교한다. 운영 데이터는 바꾸지 않는다.</summary>
public sealed partial class PolicyComparisonViewModel(PolicyComparison comparison, ILogger<PolicyComparisonViewModel> logger)
    : ScreenViewModel(logger)
{
    private CancellationTokenSource? _cancellation;

    public IReadOnlyList<PolicyVariantEditor> Variants { get; } =
    [
        new("A", PutawayPolicyType.Weighted, isIncluded: true),
        new("B", PutawayPolicyType.Nearest, isIncluded: true),
        new("C", PutawayPolicyType.AisleBalance, isIncluded: true),
        new("D", PutawayPolicyType.AbcZone, isIncluded: true),
    ];

    [ObservableProperty]
    public partial string OrderCountText { get; set; } = NumberText.Format(ComparisonOptions.Default.OrderCount);

    [ObservableProperty]
    public partial string OrdersPerHourText { get; set; } = NumberText.Format(ComparisonOptions.Default.OrdersPerHour);

    /// <summary>입고 비율(%).</summary>
    [ObservableProperty]
    public partial string InboundPercentText { get; set; } = NumberText.Format(ComparisonOptions.Default.InboundRatio * 100);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsRunning { get; private set; }

    /// <summary>진행률(0~100).</summary>
    [ObservableProperty]
    public partial double ProgressPercent { get; private set; }

    /// <summary>지금 보이는 결과를 얻은 조건. 조건 입력을 나중에 바꿔도 그대로 남는다.</summary>
    [ObservableProperty]
    public partial string ResultCondition { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResults))]
    public partial IReadOnlyList<ComparisonRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<KpiChart> Charts { get; private set; } = [];

    public bool HasResults => Rows.Count > 0;

    // 화면을 떠났다 돌아와도 결과와 진행 상황을 그대로 보여준다.
    public override Task ActivateAsync() => Task.CompletedTask;

    [RelayCommand]
    private Task RunComparisonAsync() => RunAsync(async () =>
    {
        var options = new ComparisonOptions(
            NumberText.ParseInteger(OrderCountText, "오더 수"),
            NumberText.ParseInteger(OrdersPerHourText, "시간당 건수"),
            NumberText.Parse(InboundPercentText, "입고 비율") / 100);
        PolicyVariant[] variants = [.. Variants.Where(v => v.IsIncluded).Select(v => v.ToVariant())];
        using var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        (ProgressPercent, IsRunning) = (0, true);
        try
        {
            var progress = new Progress<double>(value => ProgressPercent = Math.Max(ProgressPercent, value * 100));
            Show(options, await InBackground(() => comparison.RunAsync(options, variants, progress, cancellation.Token)));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            ShowWarning("비교를 중지했습니다. 이전 결과가 있으면 그대로 둡니다.");
        }
        finally
        {
            IsRunning = false;
            _cancellation = null;
        }
    });

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Cancel() => _cancellation?.Cancel();

    private void Show(ComparisonOptions options, IReadOnlyList<ComparisonResult> results)
    {
        ResultCondition = $"오더 {options.OrderCount:N0}건 · 시간당 {options.OrdersPerHour:N0}건 · 입고 {options.InboundRatio:P0} · 비교를 시작할 때의 랙 재고";
        Rows = [.. results.Select(r => new ComparisonRow(
            r.Variant.Name,
            Describe(r.Variant),
            Mark(r, x => -x.Kpi.PalletsPerHour, $"{r.Kpi.PalletsPerHour:N1}"),
            Mark(r, x => x.Kpi.AverageLeadTime.TotalSeconds, DisplayNames.Of(r.Kpi.AverageLeadTime)),
            Mark(r, x => x.Kpi.Percentile95LeadTime.TotalSeconds, DisplayNames.Of(r.Kpi.Percentile95LeadTime)),
            $"{r.Utilization:P1}",
            Mark(r, x => x.Kpi.TravelDistanceMeters, $"{r.Kpi.TravelDistanceMeters:N0} m"),
            $"{r.Kpi.DualCommandRatio:P1}",
            $"{r.Kpi.FillRate:P1}",
            $"{r.Kpi.Completed:N0}" + (r.Unallocated > 0 ? $" (미할당 {r.Unallocated:N0})" : ""),
            DisplayNames.Of(r.Duration),
            r.Integrity.All(c => c.IsPassed) ? "✓ 통과" : "⚠ 실패"))];
        Charts =
        [
            Chart("시간당 처리 파렛트 (높을수록 좋음)", r => r.Kpi.PalletsPerHour, v => $"{v:N1}"),
            Chart("평균 완료시간 (분, 낮을수록 좋음)", r => r.Kpi.AverageLeadTime.TotalMinutes, v => $"{v:N1}"),
            Chart("95퍼센타일 완료시간 (분, 낮을수록 좋음)", r => r.Kpi.Percentile95LeadTime.TotalMinutes, v => $"{v:N1}"),
            Chart("총 주행거리 (m, 낮을수록 좋음)", r => r.Kpi.TravelDistanceMeters, v => $"{v:N0}"),
            Chart("크레인 가동률 (%)", r => r.Utilization * 100, v => $"{v:N1}"),
            Chart("복합 동작 비율 (%)", r => r.Kpi.DualCommandRatio * 100, v => $"{v:N1}"),
            Chart("적재율 (%)", r => r.Kpi.FillRate * 100, v => $"{v:N1}"),
        ];
        if (results.All(r => r.Integrity.All(c => c.IsPassed)))
        {
            ShowSuccess($"정책 {results.Count}개의 비교를 마쳤습니다. 운영 데이터는 바뀌지 않았습니다.");
        }
        else
        {
            ShowWarning("비교는 끝났지만 무결성 검사에 실패한 정책이 있습니다. 결과를 믿지 말고 로그를 확인하세요.");
        }

        KpiChart Chart(string title, Func<ComparisonResult, double> getValue, Func<double, string> format) =>
            new(title, [.. results.Select(r => new KpiBar(r.Variant.Name, getValue(r), format(getValue(r))))]);

        // 모두 같으면 어느 것도 더 낫지 않으므로 표시하지 않는다.
        string Mark(ComparisonResult result, Func<ComparisonResult, double> getCost, string text) =>
            results.Any(r => getCost(r) > getCost(result)) && results.All(r => getCost(r) >= getCost(result)) ? $"★ {text}" : text;
    }

    private static string Describe(PolicyVariant variant) =>
        $"{DisplayNames.Of(variant.Putaway)} · {DisplayNames.Of(variant.Retrieval)}"
        + (variant.DualCommand ? " · 복합" : "") + (variant.Relocation ? " · 재배치" : "");
}
