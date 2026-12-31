using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AsrsDemo.Wms.Dashboard;
using ScottPlot.WPF;
using Wpf.Ui.Appearance;

namespace AsrsDemo.App.Controls;

/// <summary>시간대별 입고·출고 막대 차트. 마우스를 올리면 그 시간의 건수를 보여준다.</summary>
public sealed class ThroughputChart : ContentControl
{
    private const double BarWidth = 0.36;
    private const double BarOffset = 0.2;
    private const int MinAxisMax = 5;
    private const double Headroom = 1.06;

    public static readonly DependencyProperty HourlyProperty = DependencyProperty.Register(
        nameof(Hourly), typeof(IReadOnlyList<HourlyThroughput>), typeof(ThroughputChart),
        new PropertyMetadata(Array.Empty<HourlyThroughput>(), (d, _) => ((ThroughputChart)d).Draw()));

    // 다크·라이트 바탕 모두에서 색약 구분과 대비를 확인한 조합이다.
    internal static readonly Color InboundColor = Color.FromRgb(0x25, 0x7D, 0xE0);
    private static readonly Color OutboundColor = Color.FromRgb(0xD9, 0x57, 0x1E);

    private readonly WpfPlot _plot = new();
    private readonly ToolTip _toolTip;

    public ThroughputChart()
    {
        Content = _plot;
        Focusable = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        _plot.UserInputProcessor.Disable();
        // 확대 기능이 없으므로 휠은 바깥 화면을 스크롤하게 둔다.
        _toolTip = new ToolTip { PlacementTarget = _plot, Placement = System.Windows.Controls.Primitives.PlacementMode.Relative };
        _plot.MouseMove += OnMouseMove;
        _plot.MouseLeave += (_, _) => _toolTip.IsOpen = false;
        Loaded += (_, _) =>
        {
            ApplicationThemeManager.Changed += OnThemeChanged;
            Draw();
        };
        Unloaded += (_, _) =>
        {
            ApplicationThemeManager.Changed -= OnThemeChanged;
            _toolTip.IsOpen = false;
        };
    }

    public static Brush InboundBrush { get; } = CreateBrush(InboundColor);

    public static Brush OutboundBrush { get; } = CreateBrush(OutboundColor);

    public IReadOnlyList<HourlyThroughput> Hourly
    {
        get => (IReadOnlyList<HourlyThroughput>)GetValue(HourlyProperty);
        set => SetValue(HourlyProperty, value);
    }

    private void OnThemeChanged(ApplicationTheme currentApplicationTheme, Color systemAccent) => Draw();

    private void Draw()
    {
        var plot = _plot.Plot;
        ChartStyle.Reset(plot);
        AddBars(h => h.Inbound, -BarOffset, InboundColor);
        AddBars(h => h.Outbound, BarOffset, OutboundColor);

        plot.Axes.Bottom.SetTicks([.. Hourly.Select(h => (double)h.Hour)], [.. Hourly.Select(h => $"{h.Hour}")]);
        plot.Axes.Left.TickGenerator = new ScottPlot.TickGenerators.NumericAutomatic { IntegerTicksOnly = true };
        var highest = Hourly.Select(h => Math.Max(h.Inbound, h.Outbound)).DefaultIfEmpty().Max();
        plot.Axes.SetLimits(-0.6, Math.Max(1, Hourly.Count) - 0.4, 0, Math.Max(MinAxisMax, highest) * Headroom);
        _plot.Refresh();
    }

    private void AddBars(Func<HourlyThroughput, int> getValue, double offset, Color color)
    {
        var fill = new ScottPlot.Color(color.R, color.G, color.B);
        _plot.Plot.Add.Bars(Hourly.Select(h => new ScottPlot.Bar
        {
            Position = h.Hour + offset, Value = getValue(h), Size = BarWidth, FillColor = fill, LineWidth = 0,
        }).ToArray());
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        var point = e.GetPosition(_plot);
        var x = _plot.Plot.GetCoordinates((float)(point.X * _plot.DisplayScale), (float)(point.Y * _plot.DisplayScale)).X;
        if (Hourly.FirstOrDefault(h => h.Hour == (int)Math.Round(x)) is not { } hour)
        {
            _toolTip.IsOpen = false;
            return;
        }

        _toolTip.Content = $"{hour.Hour}시~{hour.Hour + 1}시\n입고 {hour.Inbound:N0} · 출고 {hour.Outbound:N0} 파렛트";
        _toolTip.HorizontalOffset = point.X + 14;
        _toolTip.VerticalOffset = point.Y + 14;
        _toolTip.IsOpen = true;
    }

    private static SolidColorBrush CreateBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
