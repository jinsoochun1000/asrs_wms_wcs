using System.Windows;
using System.Windows.Media;

namespace AsrsDemo.App.Controls;

/// <summary>범례에 쓰는 셀 견본. 랙 맵과 같은 코드로 그린다.</summary>
public sealed class RackCellSwatch : FrameworkElement
{
    public static readonly DependencyProperty AppearanceProperty = DependencyProperty.Register(
        nameof(Appearance), typeof(RackCellAppearance), typeof(RackCellSwatch),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public RackCellAppearance? Appearance
    {
        get => (RackCellAppearance?)GetValue(AppearanceProperty);
        set => SetValue(AppearanceProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => RackGridControl.CellSize;

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (Appearance is { } appearance)
        {
            RackCellStyle.Draw(
                drawingContext, new Rect(RackGridControl.CellSize), appearance, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }
    }
}
