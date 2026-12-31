using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SmartWmsWcs.Application.Models;
using SmartWmsWcs.Domain.Enums;

namespace SmartWmsWcs.Presentation.Controls;

/// <summary>
/// 단일 동(Aisle)의 좌/우 랙(20 Bay x 10 Level)과 스태커 크레인 실시간 애니메이션을 그리는 2D 캔버스
/// </summary>
public class AisleRackCanvas : FrameworkElement
{
    public static readonly DependencyProperty AisleProperty =
        DependencyProperty.Register(nameof(Aisle), typeof(int), typeof(AisleRackCanvas),
            new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SelectedLocationIdProperty =
        DependencyProperty.Register(nameof(SelectedLocationId), typeof(string), typeof(AisleRackCanvas),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public int Aisle
    {
        get => (int)GetValue(AisleProperty);
        set => SetValue(AisleProperty, value);
    }

    public string? SelectedLocationId
    {
        get => (string?)GetValue(SelectedLocationIdProperty);
        set => SetValue(SelectedLocationIdProperty, value);
    }

    public event Action<CellRenderInfo>? CellClicked;

    private IReadOnlyList<CellRenderInfo> _cells = [];
    private CraneSnapshot? _crane;
    private readonly List<(Rect Rect, CellRenderInfo Cell)> _hitBoxes = [];

    private const int BayCount = 20;
    private const int LevelCount = 10;

    // 캐시된 브러시/펜
    private static readonly Brush BgBrush = Freeze(new SolidColorBrush(Color.FromRgb(10, 17, 30)));
    private static readonly Brush TrackBrush = Freeze(new SolidColorBrush(Color.FromRgb(23, 35, 56)));
    private static readonly Brush HeaderTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(203, 213, 225)));
    private static readonly Brush AxisTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(100, 116, 139)));
    private static readonly Brush EmptyBrush = Freeze(new SolidColorBrush(Color.FromRgb(42, 52, 68)));
    private static readonly Brush OccABrush = Freeze(new SolidColorBrush(Color.FromRgb(37, 99, 235)));
    private static readonly Brush OccBBrush = Freeze(new SolidColorBrush(Color.FromRgb(8, 145, 178)));
    private static readonly Brush OccCBrush = Freeze(new SolidColorBrush(Color.FromRgb(71, 85, 105)));
    private static readonly Brush ResInBrush = Freeze(new SolidColorBrush(Color.FromRgb(234, 179, 8)));
    private static readonly Brush ResOutBrush = Freeze(new SolidColorBrush(Color.FromRgb(249, 115, 22)));
    private static readonly Brush BlockedBrush = Freeze(CreateHatchBrush());
    private static readonly Brush FaultBrush = Freeze(new SolidColorBrush(Color.FromRgb(220, 38, 38)));
    private static readonly Brush PortIbBrush = Freeze(new SolidColorBrush(Color.FromRgb(16, 185, 129)));
    private static readonly Brush PortObBrush = Freeze(new SolidColorBrush(Color.FromRgb(56, 189, 248)));
    private static readonly Brush CraneMastBrush = Freeze(new SolidColorBrush(Color.FromArgb(220, 250, 204, 21)));
    private static readonly Brush CraneLoadBrush = Freeze(new SolidColorBrush(Color.FromRgb(59, 130, 246)));
    private static readonly Brush CraneFaultBrush = Freeze(new SolidColorBrush(Color.FromRgb(239, 68, 68)));
    private static readonly Pen CellBorderPen = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(15, 23, 42)), 0.8));
    private static readonly Pen SelectedPen = Freeze(new Pen(Brushes.White, 2.0));
    private static readonly Pen TargetLinePen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(140, 56, 189, 248)), 1.2) { DashStyle = DashStyles.Dash });
    private static readonly Typeface UiTypeface = new("Segoe UI");

    public AisleRackCanvas()
    {
        ClipToBounds = true;
        Cursor = Cursors.Hand;
    }

    public void UpdateData(IReadOnlyList<CellRenderInfo> aisleCells, CraneSnapshot? crane)
    {
        _cells = aisleCells;
        _crane = crane;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var pt = e.GetPosition(this);
        for (int i = _hitBoxes.Count - 1; i >= 0; i--)
        {
            if (_hitBoxes[i].Rect.Contains(pt))
            {
                CellClicked?.Invoke(_hitBoxes[i].Cell);
                break;
            }
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        _hitBoxes.Clear();

        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 80 || h < 80) return;

        dc.DrawRoundedRectangle(BgBrush, null, new Rect(0, 0, w, h), 6, 6);

        double padLeft = 42;
        double padRight = 10;
        double padTop = 24;
        double padBottom = 16;
        double usableW = w - padLeft - padRight;
        double usableH = h - padTop - padBottom;

        double trackH = Math.Clamp(usableH * 0.14, 18, 34);
        double rackH = (usableH - trackH - 12) / 2.0;
        double bayCols = BayCount + 1; // col 0 = I/O port, col 1..20 = bays
        double cellW = usableW / bayCols;
        double cellH = rackH / LevelCount;

        // 상단 헤더 (동 번호 및 크레인 요약)
        string stateText = _crane is null ? "OFFLINE" : $"{_crane.CraneId} | {_crane.State} | ({_crane.CurrentBay:F1}, {_crane.CurrentLevel:F1})";
        var headerBrush = _crane?.State == CraneState.Fault ? CraneFaultBrush : HeaderTextBrush;
        DrawText(dc, $"A{Aisle:00} 동  —  {stateText}", 10, 4, 11.5, headerBrush, true);

        double leftRackTop = padTop;
        double trackTop = leftRackTop + rackH + 6;
        double rightRackTop = trackTop + trackH + 6;

        // 라벨 L / R
        DrawText(dc, "L-RACK", 4, leftRackTop + rackH / 2 - 7, 9, AxisTextBrush, true);
        DrawText(dc, "RAIL", 8, trackTop + trackH / 2 - 6, 9, AxisTextBrush, true);
        DrawText(dc, "R-RACK", 4, rightRackTop + rackH / 2 - 7, 9, AxisTextBrush, true);

        // X축 Bay 눈금 (5단위)
        for (int b = 1; b <= BayCount; b++)
        {
            if (b == 1 || b % 5 == 0)
            {
                double x = padLeft + b * cellW + cellW * 0.25;
                DrawText(dc, b.ToString(), x, h - padBottom + 1, 9, AxisTextBrush, false);
            }
        }

        // 셀 그리기 (L-Rack & R-Rack)
        foreach (var cell in _cells)
        {
            double x = padLeft + cell.Bay * cellW;
            double rackBaseTop = cell.Side == LocationSide.L ? leftRackTop : rightRackTop;
            double y = rackBaseTop + (LevelCount - cell.Level) * cellH;
            var rect = new Rect(x + 0.5, y + 0.5, Math.Max(2, cellW - 1), Math.Max(2, cellH - 1));

            var fill = GetCellBrush(cell);
            var pen = cell.LocationId == SelectedLocationId ? SelectedPen : CellBorderPen;
            dc.DrawRectangle(fill, pen, rect);
            _hitBoxes.Add((rect, cell));
        }

        // 크레인 레일 영역 및 I/O 포트
        var trackRect = new Rect(padLeft, trackTop, usableW, trackH);
        dc.DrawRoundedRectangle(TrackBrush, CellBorderPen, trackRect, 3, 3);
        dc.DrawLine(new Pen(AxisTextBrush, 1.5),
            new Point(padLeft + 4, trackTop + trackH / 2),
            new Point(padLeft + usableW - 4, trackTop + trackH / 2));

        // I/O 포트 (Bay 0)
        var ibRect = new Rect(padLeft + 1, trackTop + 2, Math.Max(14, cellW - 2), trackH / 2 - 3);
        var obRect = new Rect(padLeft + 1, trackTop + trackH / 2 + 1, Math.Max(14, cellW - 2), trackH / 2 - 3);
        dc.DrawRoundedRectangle(PortIbBrush, null, ibRect, 2, 2);
        dc.DrawRoundedRectangle(PortObBrush, null, obRect, 2, 2);
        if (cellW >= 18)
        {
            DrawText(dc, "IB", ibRect.Left + 2, ibRect.Top, Math.Min(9, ibRect.Height - 1), Brushes.Black, true);
            DrawText(dc, "OB", obRect.Left + 2, obRect.Top, Math.Min(9, obRect.Height - 1), Brushes.Black, true);
        }

        // 스태커 크레인 표시 (레일 X 위치 + L-Rack 내 높이 마커)
        if (_crane is not null)
        {
            double craneX = padLeft + (_crane.CurrentBay + 0.5) * cellW;
            double targetX = padLeft + (_crane.TargetBay + 0.5) * cellW;

            // 이동 목표 점선
            if (_crane.State is CraneState.MovingToPick or CraneState.MovingToPlace or CraneState.MovingToHome)
            {
                dc.DrawLine(TargetLinePen,
                    new Point(craneX, trackTop + trackH / 2),
                    new Point(targetX, trackTop + trackH / 2));
                dc.DrawEllipse(null, TargetLinePen, new Point(targetX, trackTop + trackH / 2), 5, 5);
            }

            // 레일 위 마스트 바디
            double bodyW = Math.Max(10, cellW * 0.85);
            var bodyBrush = _crane.State == CraneState.Fault ? CraneFaultBrush : CraneMastBrush;
            var bodyRect = new Rect(craneX - bodyW / 2, trackTop + 2, bodyW, trackH - 4);
            dc.DrawRoundedRectangle(bodyBrush, new Pen(Brushes.Black, 1), bodyRect, 3, 3);

            // 화물 적재 시 포크 위 파란 팔레트 표시
            if (_crane.HasLoad)
            {
                double loadSize = Math.Min(bodyW * 0.72, trackH * 0.58);
                var loadRect = new Rect(craneX - loadSize / 2, trackTop + (trackH - loadSize) / 2, loadSize, loadSize);
                dc.DrawRectangle(CraneLoadBrush, new Pen(Brushes.White, 1), loadRect);
            }

            // L-Rack 위 Y(Level) 캐리지 수직 위치 인디케이터
            double yLeft = leftRackTop + (LevelCount - _crane.CurrentLevel + 0.5) * cellH;
            dc.DrawLine(new Pen(bodyBrush, 1.8), new Point(craneX, leftRackTop), new Point(craneX, leftRackTop + rackH));
            dc.DrawEllipse(_crane.HasLoad ? CraneLoadBrush : bodyBrush, new Pen(Brushes.White, 1),
                new Point(craneX, Math.Clamp(yLeft, leftRackTop + 3, leftRackTop + rackH - 3)), 4.5, 4.5);

            // 장애 배너
            if (_crane.State == CraneState.Fault)
            {
                var badgeRect = new Rect(w - 135, 3, 125, 18);
                dc.DrawRoundedRectangle(CraneFaultBrush, null, badgeRect, 3, 3);
                DrawText(dc, "ALARM / FAULT", badgeRect.Left + 18, badgeRect.Top + 1, 10, Brushes.White, true);
            }
        }
    }

    private static Brush GetCellBrush(CellRenderInfo cell) => cell.Status switch
    {
        LocationStatus.Empty => EmptyBrush,
        LocationStatus.ReservedIn => ResInBrush,
        LocationStatus.ReservedOut => ResOutBrush,
        LocationStatus.Blocked => BlockedBrush,
        LocationStatus.Fault => FaultBrush,
        LocationStatus.Occupied => cell.AbcClass switch
        {
            AbcClass.A => OccABrush,
            AbcClass.B => OccBBrush,
            _ => OccCBrush
        },
        _ => EmptyBrush
    };

    private static void DrawText(DrawingContext dc, string text, double x, double y, double size, Brush brush, bool bold)
    {
        var ft = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            bold ? new Typeface(UiTypeface.FontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal) : UiTypeface,
            Math.Max(7, size),
            brush,
            1.0);
        dc.DrawText(ft, new Point(x, y));
    }

    private static DrawingBrush CreateHatchBrush()
    {
        var dg = new DrawingGroup();
        dg.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(20, 24, 31)), null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(100, 116, 139)), 1.5);
        dg.Children.Add(new GeometryDrawing(null, pen, new LineGeometry(new Point(0, 8), new Point(8, 0))));
        var brush = new DrawingBrush(dg)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 8, 8),
            ViewportUnits = BrushMappingMode.Absolute
        };
        brush.Freeze();
        return brush;
    }

    private static T Freeze<T>(T obj) where T : Freezable
    {
        if (obj.CanFreeze) obj.Freeze();
        return obj;
    }
}
