using System.Globalization;
using System.Windows;
using System.Windows.Media;
using SmartWmsWcs.Application.Models;

namespace SmartWmsWcs.Presentation.Controls;

/// <summary>
/// SC vs DC vs Aging 알고리즘 비교 및 적재율 추이 차트 캔버스
/// </summary>
public class ComparisonChartCanvas : FrameworkElement
{
    private AlgorithmComparisonStats? _stats;
    private static readonly Typeface UiTypeface = new("Segoe UI");

    public void UpdateStats(AlgorithmComparisonStats stats)
    {
        _stats = stats;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 120 || h < 120) return;

        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(15, 23, 42)),
            new Pen(new SolidColorBrush(Color.FromRgb(37, 54, 84)), 1), new Rect(0, 0, w, h), 6, 6);

        if (_stats is null) return;

        double midX = w * 0.52;
        DrawBarComparison(dc, new Rect(16, 16, midX - 28, h - 32));
        DrawOccupancyTrend(dc, new Rect(midX + 8, 16, w - midX - 24, h - 32));
    }

    private void DrawBarComparison(DrawingContext dc, Rect area)
    {
        DrawText(dc, "정책별 평균 공차 이동 거리 / 평균 작업 시간", area.Left, area.Top, 12, Brushes.White, true);
        if (_stats is null) return;

        var buckets = new[] { _stats.SingleCommand, _stats.DualCommand, _stats.Aging };
        var colors = new[]
        {
            new SolidColorBrush(Color.FromRgb(245, 158, 11)),
            new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            new SolidColorBrush(Color.FromRgb(16, 185, 129))
        };

        double chartTop = area.Top + 28;
        double chartBottom = area.Bottom - 28;
        double chartH = Math.Max(40, chartBottom - chartTop);
        double maxDist = Math.Max(20.0, buckets.Max(b => Math.Max(b.AvgTotalDistanceM, b.AvgEmptyDistanceM)));

        double groupW = area.Width / buckets.Length;
        for (int i = 0; i < buckets.Length; i++)
        {
            var b = buckets[i];
            double gx = area.Left + i * groupW + 18;
            double barW = Math.Max(14, (groupW - 52) / 2.0);

            double totalH = (b.AvgTotalDistanceM / maxDist) * chartH;
            double emptyH = (b.AvgEmptyDistanceM / maxDist) * chartH;

            dc.DrawRoundedRectangle(colors[i], null, new Rect(gx, chartBottom - totalH, barW, Math.Max(2, totalH)), 3, 3);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(239, 68, 68)), null,
                new Rect(gx + barW + 6, chartBottom - emptyH, barW, Math.Max(2, emptyH)), 3, 3);

            DrawText(dc, $"{b.AvgTotalDistanceM:F1}m", gx, chartBottom - totalH - 15, 9.5, colors[i], true);
            DrawText(dc, $"{b.AvgEmptyDistanceM:F1}m", gx + barW + 6, chartBottom - emptyH - 15, 9.5, new SolidColorBrush(Color.FromRgb(248, 113, 113)), true);

            string shortName = i == 0 ? "SC" : (i == 1 ? "DC" : "Aging");
            DrawText(dc, $"{shortName} ({b.CompletedCount}건)", gx, chartBottom + 6, 10, new SolidColorBrush(Color.FromRgb(203, 213, 225)), true);
        }

        dc.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(51, 65, 85)), 1),
            new Point(area.Left, chartBottom), new Point(area.Right, chartBottom));
    }

    private void DrawOccupancyTrend(DrawingContext dc, Rect area)
    {
        DrawText(dc, "실시간 창고 적재율 추이 (%)", area.Left, area.Top, 12, Brushes.White, true);
        if (_stats is null) return;

        double chartTop = area.Top + 28;
        double chartBottom = area.Bottom - 28;
        double chartH = Math.Max(40, chartBottom - chartTop);

        // 가이드 라인 (0, 25, 50, 75, 100%)
        var gridPen = new Pen(new SolidColorBrush(Color.FromRgb(30, 41, 59)), 1);
        for (int p = 0; p <= 100; p += 25)
        {
            double y = chartBottom - (p / 100.0) * chartH;
            dc.DrawLine(gridPen, new Point(area.Left + 28, y), new Point(area.Right, y));
            DrawText(dc, $"{p}%", area.Left, y - 6, 9, new SolidColorBrush(Color.FromRgb(100, 116, 139)), false);
        }

        var pts = _stats.OccupancyHistory;
        if (pts.Count < 2)
        {
            DrawText(dc, "시뮬레이션 진행 중 데이터 수집 중...", area.Left + 50, chartTop + chartH / 2 - 8, 11,
                new SolidColorBrush(Color.FromRgb(148, 163, 184)), false);
            return;
        }

        double minT = pts[0].ElapsedSeconds;
        double maxT = Math.Max(minT + 1.0, pts[^1].ElapsedSeconds);
        double plotX = area.Left + 30;
        double plotW = Math.Max(40, area.Width - 34);

        var lineGeo = new StreamGeometry();
        using (var ctx = lineGeo.Open())
        {
            for (int i = 0; i < pts.Count; i++)
            {
                double x = plotX + ((pts[i].ElapsedSeconds - minT) / (maxT - minT)) * plotW;
                double y = chartBottom - (Math.Clamp(pts[i].OccupancyPercent, 0, 100) / 100.0) * chartH;
                if (i == 0) ctx.BeginFigure(new Point(x, y), false, false);
                else ctx.LineTo(new Point(x, y), true, false);
            }
        }
        lineGeo.Freeze();
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromRgb(56, 189, 248)), 2.2), lineGeo);

        var last = pts[^1];
        DrawText(dc, $"현재: {last.OccupancyPercent:F1}%", area.Right - 80, area.Top + 1, 10.5,
            new SolidColorBrush(Color.FromRgb(56, 189, 248)), true);
    }

    private static void DrawText(DrawingContext dc, string text, double x, double y, double size, Brush brush, bool bold)
    {
        var ft = new FormattedText(
            text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            bold ? new Typeface(UiTypeface.FontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal) : UiTypeface,
            size, brush, 1.0);
        dc.DrawText(ft, new Point(x, y));
    }
}
