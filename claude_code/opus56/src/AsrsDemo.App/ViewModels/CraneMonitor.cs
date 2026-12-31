using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Contracts.Stations;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Wcs.Operations;
using AsrsDemo.Wms.Racks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AsrsDemo.App.ViewModels;

/// <summary>값만 바뀌는 상태 한 줄. 줄을 새로 만들지 않아 자주 갱신해도 화면 부담이 작다.</summary>
public sealed partial class StatusLine(string label) : ObservableObject
{
    public string Label { get; } = label;

    [ObservableProperty]
    public partial string Value { get; set; } = "";
}

/// <summary>크레인 한 대와 담당 동의 현재 모습. 모니터링과 수동 조작 화면이 함께 쓴다.</summary>
public sealed partial class CraneMonitor(ICraneDriver driver, IStationDriver stations, ICraneOperations operations) : ObservableObject
{
    private const string None = "없음";

    public int CraneNo => driver.CraneNo;

    public string Title => $"{CraneNo}동 · {CraneNo}호기";

    public ICraneDriver Driver => driver;

    public int BufferCapacity => stations.BufferCapacity;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBothSides))]
    public partial IReadOnlyList<RackCell> Cells { get; private set; } = [];

    /// <summary>랙이 크레인 양쪽에 있는 구성이면 true.</summary>
    public bool HasBothSides => Cells.Any(c => c.Side == RackSide.Right);

    [ObservableProperty]
    public partial IReadOnlyList<string> Inbound { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<string> Outbound { get; private set; } = [];

    public IReadOnlyList<StatusLine> Details { get; } =
    [
        new("모드"), new("상태"), new("현재 위치"), new("속도"), new("화물"),
        new("현재 작업"), new("복합 동작"), new("목적지"), new("가동률"), new("입고대"), new("출고대"),
    ];

    /// <summary>크레인이 서 있는 위치의 셀.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<DetailLine> NearbyCells { get; private set; } = [];

    [ObservableProperty]
    public partial CraneMode Mode { get; private set; }

    [ObservableProperty]
    public partial bool IsManualPending { get; private set; }

    [ObservableProperty]
    public partial string? LastManualResult { get; private set; }

    /// <param name="cells">창고 전체의 셀.</param>
    public void UpdateCells(IReadOnlyList<RackCell> cells)
    {
        var own = cells.Where(c => c.Aisle == CraneNo).ToList();
        if (!Cells.SequenceEqual(own))
        {
            Cells = own;
        }
    }

    public void Refresh()
    {
        var status = driver.GetStatus();
        var activity = operations.GetActivity(CraneNo);
        Mode = activity.IsOffline ? CraneMode.Offline : status.Mode;
        IsManualPending = activity.IsManualPending;
        LastManualResult = activity.LastManualResult;
        Inbound = KeepIfSame(Inbound, stations.GetInbound(CraneNo));
        Outbound = KeepIfSame(Outbound, stations.GetOutbound(CraneNo));
        foreach (var (line, value) in Details.Zip(Describe(status, activity)))
        {
            line.Value = value;
        }

        NearbyCells = KeepIfSame(NearbyCells, DescribeNearbyCells(status));
    }

    /// <summary><see cref="Details"/>와 같은 순서의 값.</summary>
    private string[] Describe(CraneStatus status, CraneActivity activity) =>
    [
        DisplayNames.Of(Mode) + (activity.IsManualPending ? " (작업 후 수동 전환)" : ""),
        DisplayNames.Of(status.State) + (activity.IsOffline ? " (마지막 수신)" : ""),
        Format(status.Position),
        $"주행 {status.TravelSpeed:N1} · 승강 {status.LiftSpeed:N1} m/s",
        status.LoadedLpn ?? None,
        activity.TaskNo ?? None,
        activity.NextTaskNo is { } next ? $"다음 {next}" : None,
        activity.ToPos is { } to ? FormatStop(to) : status.Target is { } target ? Format(target) : None,
        $"{activity.Utilization:P1}",
        DescribeBuffer(Inbound),
        DescribeBuffer(Outbound),
    ];

    private DetailLine[] DescribeNearbyCells(CraneStatus status)
    {
        if (status.Position == CranePosition.Station)
        {
            return [new("앞쪽", "입고대·출고대")];
        }

        return
        [
            .. Cells
                .Where(c => status.Position == new CranePosition(c.Bay, c.Level))
                .OrderBy(c => c.Side)
                .Select(c => new DetailLine(
                    $"{DisplayNames.Of(c.Side)} 셀",
                    $"{c.LocationCode} {(c.IsBlocked ? "사용금지 · " : "")}{DisplayNames.Of(c.Status)}{(c.Pallet is { } p ? $" · {p.Lpn}" : "")}")),
        ];
    }

    private static string DescribeBuffer(IReadOnlyList<string> pallets) => pallets.Count switch
    {
        0 => "비어 있음",
        1 => pallets[0],
        _ => $"{pallets[0]} 외 {pallets.Count - 1}",
    };

    // 이동 중에는 가장 가까운 칸·층으로 표시한다.
    private static string Format(CranePosition position)
    {
        var (bay, level) = (Math.Round(position.Bay), Math.Round(position.Level));
        return bay == CranePosition.Station.Bay && level == CranePosition.Station.Level ? "입출고대 앞" : $"{bay:N0}칸 {level:N0}층";
    }

    private static string FormatStop(string position) => position switch
    {
        _ when !StationCode.IsStation(position) => $"셀 {position}",
        _ when position.EndsWith("-IN", StringComparison.Ordinal) => "입고대",
        _ => "출고대",
    };

    /// <summary>내용이 같으면 기존 목록을 돌려줘 화면을 다시 그리지 않게 한다.</summary>
    private static IReadOnlyList<T> KeepIfSame<T>(IReadOnlyList<T> current, IReadOnlyList<T> next) =>
        current.SequenceEqual(next) ? current : next;
}
