using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using AsrsDemo.Wms.Racks;

namespace AsrsDemo.App.Controls;

/// <summary>
/// 랙 한 면을 칸(가로) × 층(세로, 1층이 아래) 격자로 직접 그린다.
/// 클릭이나 방향키로 셀을 고르고, 마우스를 올리면 요약을 보여준다.
/// </summary>
public sealed class RackGridControl : FrameworkElement
{
    public static readonly Size CellSize = new(24, 20);

    private const double Gap = 2;
    private const double LeftLabelWidth = 24;
    private const double BottomLabelHeight = 18;
    private const double LabelFontSize = 11;

    public static readonly DependencyProperty CellsProperty = DependencyProperty.Register(
        nameof(Cells), typeof(IReadOnlyList<RackCell>), typeof(RackGridControl),
        new FrameworkPropertyMetadata(
            Array.Empty<RackCell>(),
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
            (d, e) => ((RackGridControl)d).IndexCells((IReadOnlyList<RackCell>?)e.NewValue ?? [])));

    public static readonly DependencyProperty ColorModeProperty = DependencyProperty.Register(
        nameof(ColorMode), typeof(RackColorMode), typeof(RackGridControl),
        new FrameworkPropertyMetadata(RackColorMode.Status, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SelectedCellProperty = DependencyProperty.Register(
        nameof(SelectedCell), typeof(RackCell), typeof(RackGridControl),
        new FrameworkPropertyMetadata(
            null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(RackGridControl),
        new FrameworkPropertyMetadata(
            Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Typeface LabelTypeface = new("Segoe UI");

    private readonly ToolTip _toolTip;
    private Dictionary<(int Bay, int Level), RackCell> _cellAt = [];
    private RackCell? _hovered;
    private int _bays;
    private int _levels;

    public RackGridControl()
    {
        Focusable = true;
        FocusVisualStyle = null;
        _toolTip = new ToolTip { PlacementTarget = this, Placement = PlacementMode.Relative };
        Unloaded += (_, _) => SetHovered(null);
    }

    public IReadOnlyList<RackCell> Cells
    {
        get => (IReadOnlyList<RackCell>)GetValue(CellsProperty);
        set => SetValue(CellsProperty, value);
    }

    public RackColorMode ColorMode
    {
        get => (RackColorMode)GetValue(ColorModeProperty);
        set => SetValue(ColorModeProperty, value);
    }

    public RackCell? SelectedCell
    {
        get => (RackCell?)GetValue(SelectedCellProperty);
        set => SetValue(SelectedCellProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public RackCell? HitTestCell(Point point)
    {
        var column = (int)Math.Floor((point.X - LeftLabelWidth) / (CellSize.Width + Gap));
        var row = (int)Math.Floor(point.Y / (CellSize.Height + Gap));
        return _cellAt.GetValueOrDefault((column + 1, _levels - row));
    }

    public Rect GetCellBounds(int bay, int level) => new(
        new Point(LeftLabelWidth + ((bay - 1) * (CellSize.Width + Gap)), (_levels - level) * (CellSize.Height + Gap)),
        CellSize);

    protected override Size MeasureOverride(Size availableSize) => new(
        LeftLabelWidth + (_bays * (CellSize.Width + Gap)),
        (_levels * (CellSize.Height + Gap)) + BottomLabelHeight);

    protected override void OnRender(DrawingContext drawingContext)
    {
        // 셀 사이 틈에서도 마우스 이벤트를 받도록 투명 배경을 깐다.
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        foreach (var cell in Cells)
        {
            RackCellStyle.Draw(
                drawingContext, GetCellBounds(cell.Bay, cell.Level), RackCellStyle.Get(cell, ColorMode), pixelsPerDip);
        }

        for (var level = 1; level <= _levels; level++)
        {
            var text = CreateLabel(level, pixelsPerDip);
            var bounds = GetCellBounds(1, level);
            drawingContext.DrawText(text, new Point(
                LeftLabelWidth - 6 - text.Width, bounds.Y + ((bounds.Height - text.Height) / 2)));
        }

        for (var bay = 1; bay <= _bays; bay++)
        {
            var text = CreateLabel(bay, pixelsPerDip);
            var bounds = GetCellBounds(bay, 1);
            drawingContext.DrawText(text, new Point(bounds.X + ((bounds.Width - text.Width) / 2), bounds.Bottom + Gap));
        }

        if (SelectedCell is { } selected && Contains(selected))
        {
            drawingContext.DrawRoundedRectangle(
                null, new Pen(Foreground, 2.5), Rect.Inflate(GetCellBounds(selected.Bay, selected.Level), 1, 1), 3, 3);
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        if (HitTestCell(e.GetPosition(this)) is { } cell)
        {
            SetCurrentValue(SelectedCellProperty, cell);
        }

        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        (int Bay, int Level)? step = e.Key switch
        {
            Key.Left => (-1, 0),
            Key.Right => (1, 0),
            Key.Up => (0, 1),
            Key.Down => (0, -1),
            _ => null,
        };
        if (step is not { } move)
        {
            return;
        }

        var next = SelectedCell is { } selected && Contains(selected)
            ? (selected.Bay + move.Bay, selected.Level + move.Level)
            : (1, 1);
        if (_cellAt.TryGetValue(next, out var cell))
        {
            SetCurrentValue(SelectedCellProperty, cell);
        }

        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        SetHovered(HitTestCell(e.GetPosition(this)));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        SetHovered(null);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private bool Contains(RackCell cell) =>
        _cellAt.TryGetValue((cell.Bay, cell.Level), out var own) && own.LocationCode == cell.LocationCode;

    private void IndexCells(IReadOnlyList<RackCell> cells)
    {
        _cellAt = cells.ToDictionary(c => (c.Bay, c.Level));
        _bays = cells.Count == 0 ? 0 : cells.Max(c => c.Bay);
        _levels = cells.Count == 0 ? 0 : cells.Max(c => c.Level);
        SetHovered(null);
    }

    private void SetHovered(RackCell? cell)
    {
        if (ReferenceEquals(cell, _hovered))
        {
            return;
        }

        _hovered = cell;
        if (cell is null)
        {
            _toolTip.IsOpen = false;
            return;
        }

        var bounds = GetCellBounds(cell.Bay, cell.Level);
        _toolTip.Content = Describe(cell);
        _toolTip.HorizontalOffset = bounds.Right + 6;
        _toolTip.VerticalOffset = bounds.Bottom + 6;
        _toolTip.IsOpen = true;
    }

    private static string Describe(RackCell cell)
    {
        var lines = new List<string> { $"{cell.LocationCode} · {DisplayNames.Of(cell.Status)}" };
        if (cell.Pallet is { } pallet)
        {
            lines.Add($"{pallet.ItemName} ({pallet.AbcClass})");
            lines.Add($"{pallet.Lpn} · 경과 {pallet.AgeDays}일");
        }

        if (cell.IsBlocked)
        {
            lines.Add($"사용금지: {cell.BlockReason}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    private FormattedText CreateLabel(int number, double pixelsPerDip) => new(
        number.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
        LabelTypeface, LabelFontSize, Foreground, pixelsPerDip);
}
