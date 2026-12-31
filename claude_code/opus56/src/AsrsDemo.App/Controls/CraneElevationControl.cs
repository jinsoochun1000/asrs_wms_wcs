using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Documents;
using System.Windows.Media;
using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Wms.Racks;

namespace AsrsDemo.App.Controls;

/// <summary>
/// 동 하나의 정면도. 양쪽 랙이면 셀의 왼쪽 반은 좌측 랙, 오른쪽 반은 우측 랙이다.
/// 랙과 버퍼는 바뀔 때만 그리고, 크레인은 따로 떼어 화면 주사율에 맞춰 움직인 만큼만 다시 그린다.
/// </summary>
public sealed class CraneElevationControl : FrameworkElement
{
    private const double Gap = 2;
    private const double CellHeight = 18;
    private const double MinCellWidth = 26;
    private const double MaxCellWidth = 62;
    private const double LevelLabelWidth = 20;
    private const double SlotWidth = 20;
    private const double TopRailHeight = 8;
    private const double BottomRailHeight = 6;
    private const double BayLabelHeight = 16;
    private const double LabelFontSize = 11;

    // 입고대와 출고대를 각각 이름 한 줄, 버퍼 한 줄로 쌓는다.
    private const int StationRows = 4;

    public static readonly DependencyProperty DriverProperty = DependencyProperty.Register(
        nameof(Driver), typeof(ICraneDriver), typeof(CraneElevationControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CellsProperty = DependencyProperty.Register(
        nameof(Cells), typeof(IReadOnlyList<RackCell>), typeof(CraneElevationControl),
        new FrameworkPropertyMetadata(
            Array.Empty<RackCell>(),
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
            (d, e) => ((CraneElevationControl)d).CountCells((IReadOnlyList<RackCell>?)e.NewValue ?? [])));

    public static readonly DependencyProperty InboundProperty = RegisterBuffer(nameof(Inbound));

    public static readonly DependencyProperty OutboundProperty = RegisterBuffer(nameof(Outbound));

    public static readonly DependencyProperty BufferCapacityProperty = DependencyProperty.Register(
        nameof(BufferCapacity), typeof(int), typeof(CraneElevationControl),
        new FrameworkPropertyMetadata(
            0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(CraneElevationControl),
        new FrameworkPropertyMetadata(
            Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Typeface LabelTypeface = new("Segoe UI, Malgun Gothic");
    private static readonly Brush CargoFill = CreateBrush(0xFA, 0xB2, 0x19);
    private static readonly Brush CargoInk = CreateBrush(0x0B, 0x0B, 0x0B);

    private readonly DrawingVisual _crane = new();
    private CraneFrame? _drawn;
    private int _bays;
    private int _levels;
    private bool _hasBothSides;

    public CraneElevationControl()
    {
        AddVisualChild(_crane);
        Loaded += (_, _) => CompositionTarget.Rendering += OnRendering;
        Unloaded += (_, _) => CompositionTarget.Rendering -= OnRendering;
    }

    /// <summary>화면을 그릴 때마다 위치를 물어볼 크레인.</summary>
    public ICraneDriver? Driver
    {
        get => (ICraneDriver?)GetValue(DriverProperty);
        set => SetValue(DriverProperty, value);
    }

    /// <summary>이 동의 모든 랙 셀.</summary>
    public IReadOnlyList<RackCell> Cells
    {
        get => (IReadOnlyList<RackCell>)GetValue(CellsProperty);
        set => SetValue(CellsProperty, value);
    }

    public IReadOnlyList<string> Inbound
    {
        get => (IReadOnlyList<string>)GetValue(InboundProperty);
        set => SetValue(InboundProperty, value);
    }

    public IReadOnlyList<string> Outbound
    {
        get => (IReadOnlyList<string>)GetValue(OutboundProperty);
        set => SetValue(OutboundProperty, value);
    }

    public int BufferCapacity
    {
        get => (int)GetValue(BufferCapacityProperty);
        set => SetValue(BufferCapacityProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    protected override int VisualChildrenCount => 1;

    // 랙 왼쪽에 버퍼와, 크레인이 입출고대 앞에 서는 0번째 칸이 있다.
    private double StationLeft => LevelLabelWidth + (BufferCapacity * SlotWidth);

    private double RowsBottom => TopRailHeight + (Math.Max(_levels, StationRows) * (CellHeight + Gap));

    private double Pitch => _bays == 0
        ? MinCellWidth + Gap
        : Math.Clamp((ActualWidth - StationLeft) / (_bays + 1), MinCellWidth + Gap, MaxCellWidth + Gap);

    /// <summary>크레인 위치(칸·층, 이동 중이면 소수)에 해당하는 셀 영역.</summary>
    public Rect GetBounds(double bay, double level) => new(
        StationLeft + (bay * Pitch), RowsBottom - (level * (CellHeight + Gap)), Pitch - Gap, CellHeight);

    protected override Visual GetVisualChild(int index) => _crane;

    protected override Size MeasureOverride(Size availableSize)
    {
        var minWidth = StationLeft + ((_bays + 1) * (MinCellWidth + Gap));
        var maxWidth = StationLeft + ((_bays + 1) * (MaxCellWidth + Gap));
        return new Size(
            double.IsInfinity(availableSize.Width) ? minWidth : Math.Clamp(availableSize.Width, minWidth, maxWidth),
            RowsBottom + BottomRailHeight + BayLabelHeight);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (var cell in Cells)
        {
            var bounds = GetBounds(cell.Bay, cell.Level);
            var width = _hasBothSides ? (bounds.Width - 1) / 2 : bounds.Width;
            RackCellStyle.Draw(
                drawingContext,
                new Rect(cell.Side == RackSide.Left ? bounds.X : bounds.Right - width, bounds.Y, width, bounds.Height),
                RackCellStyle.Get(cell, RackColorMode.Status),
                pixelsPerDip);
        }

        var railPen = new Pen(Foreground, 2);
        var railRight = GetBounds(_bays, 1).Right;
        drawingContext.DrawLine(railPen, new Point(StationLeft, TopRailHeight - 4), new Point(railRight, TopRailHeight - 4));
        drawingContext.DrawLine(railPen, new Point(StationLeft, RowsBottom + 3), new Point(railRight, RowsBottom + 3));

        for (var level = 1; level <= _levels; level++)
        {
            var text = CreateText(level.ToString(CultureInfo.InvariantCulture), Foreground, pixelsPerDip);
            drawingContext.DrawText(text, new Point(
                LevelLabelWidth - 6 - text.Width, GetBounds(0, level).Y + ((CellHeight - text.Height) / 2)));
        }

        for (var bay = 1; bay <= _bays; bay++)
        {
            var text = CreateText(bay.ToString(CultureInfo.InvariantCulture), Foreground, pixelsPerDip);
            var bounds = GetBounds(bay, 1);
            drawingContext.DrawText(text, new Point(
                bounds.X + ((bounds.Width - text.Width) / 2), RowsBottom + BottomRailHeight));
        }

        DrawBuffer(drawingContext, "입고대", Inbound, level: 1, pixelsPerDip);
        DrawBuffer(drawingContext, "출고대", Outbound, level: 3, pixelsPerDip);

        // 크기나 테마가 바뀌었을 수 있으므로 크레인도 다시 그린다.
        _drawn = null;
        DrawCrane();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private void DrawBuffer(DrawingContext dc, string name, IReadOnlyList<string> pallets, int level, double pixelsPerDip)
    {
        var slotPen = new Pen(Foreground, 1);
        for (var i = 0; i < BufferCapacity; i++)
        {
            // 맨 앞 파렛트가 크레인 쪽(오른쪽)에 오게 한다.
            var slot = new Rect(
                StationLeft - ((i + 1) * SlotWidth), GetBounds(0, level).Y + 1.5, SlotWidth - 3, CellHeight - 3);
            dc.DrawRectangle(i < pallets.Count ? CargoFill : null, slotPen, slot);
        }

        var text = CreateText($"{name} {pallets.Count}/{BufferCapacity}", Foreground, pixelsPerDip);
        dc.DrawText(text, new Point(
            Math.Max(0, StationLeft - 3 - text.Width), GetBounds(0, level + 1).Y + ((CellHeight - text.Height) / 2)));
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (IsVisible)
        {
            DrawCrane();
        }
    }

    private void DrawCrane()
    {
        CraneFrame? frame = Driver is { } driver && _bays > 0 ? CraneFrame.From(driver.GetStatus()) : null;
        if (frame == _drawn && frame is not null)
        {
            return;
        }

        _drawn = frame;
        using var dc = _crane.RenderOpen();
        if (frame is null)
        {
            return;
        }

        if (frame.Target is { } target)
        {
            var targetPen = new Pen(Foreground, 1.5) { DashStyle = DashStyles.Dash };
            dc.DrawRectangle(null, targetPen, GetBounds(target.Bay, target.Level));
        }

        var carriage = GetBounds(frame.Position.Bay, frame.Position.Level);
        var center = carriage.X + (carriage.Width / 2);

        // 마스트와 주행부
        dc.PushOpacity(0.75);
        dc.DrawRectangle(Foreground, null, new Rect(center - 2.5, TopRailHeight - 4, 5, RowsBottom - TopRailHeight + 7));
        dc.Pop();
        dc.DrawRectangle(Foreground, null, new Rect(center - 11, RowsBottom - 1, 22, 5));

        // 포크는 나온 만큼 해당 랙 쪽으로 뻗고, 화물이 있으면 함께 움직인다.
        var direction = frame.ForkSide == RackSide.Left ? -1 : 1;
        var reach = frame.ForkExtension * carriage.Width / 4;
        var forkWidth = (carriage.Width / 2) - 1;
        var fork = new Rect(center - (forkWidth / 2) + (direction * reach), carriage.Bottom - 5, forkWidth, 2.5);
        if (frame.LoadedLpn is not null)
        {
            dc.DrawRectangle(
                CargoFill, new Pen(CargoInk, 1), new Rect(fork.X + 0.5, carriage.Y + 2.5, fork.Width - 1, fork.Y - carriage.Y - 2.5));
        }

        dc.DrawRectangle(CargoFill, new Pen(CargoInk, 0.5), fork);
        dc.DrawRectangle(Foreground, null, new Rect(carriage.X, carriage.Bottom - 2.5, carriage.Width, 3.5));
        dc.DrawRectangle(null, new Pen(Foreground, 1.5), carriage);
    }

    private void CountCells(IReadOnlyList<RackCell> cells)
    {
        _bays = cells.Count == 0 ? 0 : cells.Max(c => c.Bay);
        _levels = cells.Count == 0 ? 0 : cells.Max(c => c.Level);
        _hasBothSides = cells.Select(c => c.Side).Distinct().Count() > 1;
    }

    private static DependencyProperty RegisterBuffer(string name) => DependencyProperty.Register(
        name, typeof(IReadOnlyList<string>), typeof(CraneElevationControl),
        new FrameworkPropertyMetadata(Array.Empty<string>(), FrameworkPropertyMetadataOptions.AffectsRender));

    private static FormattedText CreateText(string text, Brush brush, double pixelsPerDip) => new(
        text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelTypeface, LabelFontSize, brush, pixelsPerDip);

    private static SolidColorBrush CreateBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    /// <summary>크레인 그림을 정하는 값. 같으면 다시 그리지 않는다.</summary>
    private sealed record CraneFrame(
        CranePosition Position, CranePosition? Target, double ForkExtension, RackSide ForkSide, string? LoadedLpn)
    {
        public static CraneFrame From(CraneStatus status) => new(
            status.Position,
            status.Target,
            status.ForkExtension,
            // 입고대와 출고대는 크레인 왼쪽에 그리므로 그쪽으로 뻗는다.
            status.Position == CranePosition.Station ? RackSide.Left : status.ForkSide,
            status.LoadedLpn);
    }
}
