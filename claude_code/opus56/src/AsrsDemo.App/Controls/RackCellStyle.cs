using System.Globalization;
using System.Windows;
using System.Windows.Media;
using AsrsDemo.Domain.Items;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Wms.Racks;

namespace AsrsDemo.App.Controls;

public enum RackColorMode
{
    Status,
    Abc,
    Age,
}

/// <summary>셀 하나의 모양. 색만으로 구분하지 않도록 기호를 함께 쓴다.</summary>
public sealed record RackCellAppearance(Brush Fill, Brush MarkBrush, string Mark, bool IsBlocked);

public sealed record RackLegendItem(string Label, RackCellAppearance Appearance);

/// <summary>
/// 랙 맵과 범례가 함께 쓰는 색·기호 규칙. 색은 색약 구분과 명도 단계를 확인한 조합이며
/// 다크·라이트 테마에서 같은 의미를 유지하도록 테마와 무관하게 고정한다.
/// </summary>
public static class RackCellStyle
{
    private static readonly Brush DarkInk = Solid(0x0B, 0x0B, 0x0B);
    private static readonly Brush LightInk = Solid(0xFF, 0xFF, 0xFF);

    private static readonly Brush BlockedFill = Solid(0xF4, 0xF4, 0xF4);

    private static readonly RackCellAppearance Empty = new(Solid(0x80, 0x80, 0x80, 0x48), DarkInk, "", false);
    private static readonly RackCellAppearance Occupied = new(Solid(0x25, 0x7D, 0xE0), LightInk, "■", false);
    private static readonly RackCellAppearance InReserved = new(Solid(0x98, 0xC8, 0x3A), DarkInk, "↓", false);
    private static readonly RackCellAppearance OutReserved = new(Solid(0xD9, 0x57, 0x1E), LightInk, "↑", false);

    private static readonly Dictionary<AbcClass, RackCellAppearance> Zones = new()
    {
        [AbcClass.A] = new(Solid(0x25, 0x7D, 0xE0), LightInk, "", false),
        [AbcClass.B] = new(Solid(0xF4, 0x72, 0x30), DarkInk, "", false),
        [AbcClass.C] = new(Solid(0x00, 0xB8, 0x94), DarkInk, "", false),
    };

    // 오래될수록 짙은 한 가지 색. 기호는 단계 번호다.
    private static readonly (int MaxDays, string Label, RackCellAppearance Appearance)[] Ages =
    [
        (30, "30일 이하", new(Solid(0x84, 0xB9, 0xF3), DarkInk, "1", false)),
        (60, "31~60일", new(Solid(0x51, 0x9C, 0xED), DarkInk, "2", false)),
        (90, "61~90일", new(Solid(0x23, 0x70, 0xCD), LightInk, "3", false)),
        (int.MaxValue, "91일 이상", new(Solid(0x17, 0x57, 0xAC), LightInk, "4", false)),
    ];

    private static readonly Typeface MarkTypeface = new("Segoe UI Semibold, Malgun Gothic");
    private static readonly Pen BlockPen = CreateBlockPen(1.5);
    private static readonly Brush BlockHatch = CreateHatch();

    public static RackCellAppearance Get(RackCell cell, RackColorMode mode)
    {
        var appearance = mode switch
        {
            RackColorMode.Status => cell.Status switch
            {
                LocationStatus.Empty => Empty,
                LocationStatus.InReserved => InReserved,
                LocationStatus.Occupied => Occupied,
                LocationStatus.OutReserved => OutReserved,
                _ => throw new ArgumentOutOfRangeException(nameof(cell), cell.Status, null),
            },
            RackColorMode.Abc => Zones[cell.Zone] with { Mark = cell.Pallet?.AbcClass.ToString() ?? "" },
            RackColorMode.Age => cell.Pallet is { } pallet
                ? Ages.First(a => pallet.AgeDays <= a.MaxDays).Appearance
                : Empty,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };

        return cell.IsBlocked ? appearance with { IsBlocked = true } : appearance;
    }

    public static IReadOnlyList<RackLegendItem> GetLegend(RackColorMode mode)
    {
        IEnumerable<RackLegendItem> items = mode switch
        {
            RackColorMode.Status =>
            [
                new("공셀", Empty), new("적재", Occupied), new("입고예약", InReserved), new("출고예약", OutReserved),
            ],
            RackColorMode.Abc =>
            [
                .. Zones.Select(z => new RackLegendItem($"{z.Key} 구역", z.Value)),
                new("셀 안 글자: 적재 품목의 등급", Empty with { Mark = "A" }),
            ],
            RackColorMode.Age => [new("재고 없음", Empty), .. Ages.Select(a => new RackLegendItem(a.Label, a.Appearance))],
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };

        return [.. items, new("사용금지", Empty with { IsBlocked = true })];
    }

    public static void Draw(DrawingContext dc, Rect bounds, RackCellAppearance appearance, double pixelsPerDip)
    {
        // 빨강 빗금이 다른 색에 묻히지 않도록 사용금지 셀은 밝은 바탕을 쓴다. 원래 상태는 기호로 남는다.
        dc.DrawRoundedRectangle(appearance.IsBlocked ? BlockedFill : appearance.Fill, null, bounds, 2, 2);
        if (appearance.IsBlocked)
        {
            dc.DrawRoundedRectangle(BlockHatch, BlockPen, Rect.Inflate(bounds, -0.75, -0.75), 2, 2);
        }

        if (appearance.Mark.Length > 0)
        {
            var text = new FormattedText(
                appearance.Mark, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                MarkTypeface, 11, appearance.IsBlocked ? DarkInk : appearance.MarkBrush, pixelsPerDip);
            dc.DrawText(text, new Point(
                bounds.X + ((bounds.Width - text.Width) / 2),
                bounds.Y + ((bounds.Height - text.Height) / 2)));
        }
    }

    private static Brush Solid(byte r, byte g, byte b, byte a = 0xFF)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Pen CreateBlockPen(double thickness)
    {
        var pen = new Pen(Solid(0xDC, 0x3C, 0x3D), thickness);
        pen.Freeze();
        return pen;
    }

    private static Brush CreateHatch()
    {
        const double tile = 6;
        var lines = new GeometryGroup
        {
            Children =
            {
                new LineGeometry(new Point(0, tile), new Point(tile, 0)),
                new LineGeometry(new Point(-1, 1), new Point(1, -1)),
                new LineGeometry(new Point(tile - 1, tile + 1), new Point(tile + 1, tile - 1)),
            },
        };
        var brush = new DrawingBrush(new GeometryDrawing(null, CreateBlockPen(1.5), lines))
        {
            TileMode = TileMode.Tile,
            Viewbox = new Rect(0, 0, tile, tile),
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, tile, tile),
            ViewportUnits = BrushMappingMode.Absolute,
        };
        brush.Freeze();
        return brush;
    }
}
