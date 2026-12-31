using System.Windows;
using System.Windows.Controls;
using ScottPlot.WPF;
using Wpf.Ui.Appearance;

namespace AsrsDemo.App.Controls;

/// <param name="Text">막대 위에 적을 값.</param>
public sealed record KpiBar(string Name, double Value, string Text);

/// <summary>KPI 하나를 정책별로 비교하는 막대 차트. 값을 막대 위에 바로 적고 세로축은 0에서 시작한다.</summary>
public sealed class KpiBarChart : ContentControl
{
    private const double BarWidth = 0.5;
    // 막대 위의 글자가 들어갈 자리.
    private const double Headroom = 1.18;

    public static readonly DependencyProperty BarsProperty = DependencyProperty.Register(
        nameof(Bars), typeof(IReadOnlyList<KpiBar>), typeof(KpiBarChart),
        new PropertyMetadata(Array.Empty<KpiBar>(), (d, _) => ((KpiBarChart)d).Draw()));

    private readonly WpfPlot _plot = new();

    public KpiBarChart()
    {
        Content = _plot;
        Focusable = false;
        IsHitTestVisible = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        _plot.UserInputProcessor.Disable();
        Loaded += (_, _) =>
        {
            ApplicationThemeManager.Changed += OnThemeChanged;
            Draw();
        };
        Unloaded += (_, _) => ApplicationThemeManager.Changed -= OnThemeChanged;
    }

    public IReadOnlyList<KpiBar> Bars
    {
        get => (IReadOnlyList<KpiBar>)GetValue(BarsProperty);
        set => SetValue(BarsProperty, value);
    }

    private void OnThemeChanged(ApplicationTheme currentApplicationTheme, System.Windows.Media.Color systemAccent) => Draw();

    private void Draw()
    {
        var plot = _plot.Plot;
        ChartStyle.Reset(plot);
        var fill = ThroughputChart.InboundColor;
        plot.Add.Bars(Bars.Select((b, i) => new ScottPlot.Bar
        {
            Position = i, Value = b.Value, Size = BarWidth, FillColor = new ScottPlot.Color(fill.R, fill.G, fill.B), LineWidth = 0,
        }).ToArray());
        foreach (var (i, bar) in Bars.Index())
        {
            var text = plot.Add.Text(bar.Text, i, bar.Value);
            text.LabelFontName = ChartStyle.FontName;
            text.LabelFontColor = ChartStyle.Ink;
            text.LabelFontSize = 13;
            text.LabelAlignment = ScottPlot.Alignment.LowerCenter;
        }

        plot.Axes.Bottom.SetTicks([.. Bars.Select((_, i) => (double)i)], [.. Bars.Select(b => b.Name)]);
        // 값을 막대 위에 적으므로 세로축 숫자와 눈금선은 뺀다.
        plot.Axes.Left.IsVisible = false;
        plot.Grid.YAxisStyle.IsVisible = false;
        var highest = Bars.Select(b => b.Value).DefaultIfEmpty().Max();
        plot.Axes.SetLimits(-0.6, Math.Max(1, Bars.Count) - 0.4, 0, highest > 0 ? highest * Headroom : 1);
        _plot.Refresh();
    }
}
