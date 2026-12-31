using ScottPlot;
using Wpf.Ui.Appearance;

namespace AsrsDemo.App.Controls;

/// <summary>막대 차트의 공통 모양. 현재 테마에 맞는 글자색과 옅은 가로 눈금을 쓴다.</summary>
internal static class ChartStyle
{
    public const string FontName = "Malgun Gothic";

    // 맨 위 눈금의 숫자가 잘리지 않도록 위쪽 축은 여백으로만 쓴다.
    private const float TopMargin = 12;

    public static Color Ink => Color.FromHex(ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark ? "#C8C8C8" : "#5C5C5C");

    /// <summary>그린 것을 모두 지우고 축과 눈금의 모양을 맞춘다.</summary>
    public static void Reset(Plot plot)
    {
        plot.Clear();
        plot.FigureBackground.Color = Colors.Transparent;
        plot.DataBackground.Color = Colors.Transparent;
        plot.Axes.Color(Ink);
        plot.Axes.Right.IsVisible = false;
        plot.Axes.Top.FrameLineStyle.Width = 0;
        plot.Axes.Top.MajorTickStyle.Length = 0;
        plot.Axes.Top.MinorTickStyle.Length = 0;
        plot.Axes.Top.TickLabelStyle.IsVisible = false;
        plot.Axes.Top.MinimumSize = TopMargin;
        plot.Axes.Left.FrameLineStyle.Width = 0;
        plot.Axes.Left.MinorTickStyle.Length = 0;
        plot.Axes.Left.TickLabelStyle.FontName = FontName;
        plot.Axes.Bottom.MajorTickStyle.Length = 0;
        plot.Axes.Bottom.TickLabelStyle.FontName = FontName;
        plot.Grid.XAxisStyle.IsVisible = false;
        plot.Grid.MajorLineColor = Ink.WithAlpha(0.2);
    }
}
