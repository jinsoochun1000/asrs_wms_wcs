using System.Globalization;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Items;

namespace AsrsDemo.Domain.Warehouse;

public sealed class Location : IVersioned
{
    private static readonly StateTransitions<LocationStatus> Transitions = new(new Dictionary<LocationStatus, LocationStatus[]>
    {
        [LocationStatus.Empty] = [LocationStatus.InReserved],
        [LocationStatus.InReserved] = [LocationStatus.Occupied, LocationStatus.Empty],
        [LocationStatus.Occupied] = [LocationStatus.OutReserved],
        [LocationStatus.OutReserved] = [LocationStatus.Empty, LocationStatus.Occupied],
    });

    public Location(
        int aisle, RackSide side, int bay, int level, int depth, double maxWeight, HeightClass heightClass, AbcClass zone)
    {
        LocationCode = FormatCode(aisle, side, bay, level, depth);
        Aisle = aisle;
        Side = side;
        Bay = bay;
        Level = level;
        Depth = depth;
        MaxWeight = maxWeight;
        HeightClass = heightClass;
        Zone = zone;
    }

    public string LocationCode { get; private set; }
    public int Aisle { get; private set; }
    public RackSide Side { get; private set; }
    public int Bay { get; private set; }
    public int Level { get; private set; }
    public int Depth { get; private set; }
    public LocationStatus Status { get; private set; } = LocationStatus.Empty;

    /// <summary>사용금지 여부. 적재 상태와 별개로 관리한다.</summary>
    public bool IsBlocked { get; private set; }

    public string? BlockReason { get; private set; }
    public double MaxWeight { get; private set; }
    public HeightClass HeightClass { get; private set; }
    public AbcClass Zone { get; private set; }
    public int Version { get; private set; }

    /// <summary>동-면-칸-층-깊이. 예: 01-L-05-03-1</summary>
    public static string FormatCode(int aisle, RackSide side, int bay, int level, int depth) =>
        $"{aisle:00}-{(side == RackSide.Left ? 'L' : 'R')}-{bay:00}-{level:00}-{depth}";

    /// <summary>로케이션 코드에서 크레인이 설 칸과 층을 읽는다.</summary>
    public static CranePosition ParsePosition(string locationCode)
    {
        var parts = locationCode.Split('-');
        return parts.Length == 5
            ? new CranePosition(int.Parse(parts[2], CultureInfo.InvariantCulture), int.Parse(parts[3], CultureInfo.InvariantCulture))
            : throw new ArgumentException($"로케이션 코드가 아닙니다: {locationCode}", nameof(locationCode));
    }

    /// <summary>크기만 보고 화물을 넣을 수 있는지 판단한다. High 셀에는 Low 화물도 들어간다.</summary>
    public bool Fits(double weight, HeightClass height) =>
        weight <= MaxWeight && (height == HeightClass.Low || HeightClass == HeightClass.High);

    public void ReserveInbound()
    {
        EnsureNotBlocked();
        MoveTo(LocationStatus.InReserved);
    }

    public void CompleteInbound() => MoveFrom(LocationStatus.InReserved, LocationStatus.Occupied);

    public void CancelInbound() => MoveFrom(LocationStatus.InReserved, LocationStatus.Empty);

    public void ReserveOutbound()
    {
        EnsureNotBlocked();
        MoveTo(LocationStatus.OutReserved);
    }

    /// <summary>크레인이 셀에서 파렛트를 꺼낸 시점에 호출한다.</summary>
    public void CompleteOutbound() => MoveFrom(LocationStatus.OutReserved, LocationStatus.Empty);

    public void CancelOutbound() => MoveFrom(LocationStatus.OutReserved, LocationStatus.Occupied);

    /// <summary>수동 조작으로 꺼낸 결과를 반영한다. 이미 일어난 일이므로 사용금지여도 받아들인다.</summary>
    public void TakeOutManually()
    {
        MoveFrom(LocationStatus.Occupied, LocationStatus.OutReserved);
        MoveTo(LocationStatus.Empty);
    }

    /// <summary>수동 조작으로 넣은 결과를 반영한다. 이미 일어난 일이므로 사용금지여도 받아들인다.</summary>
    public void PutInManually()
    {
        MoveFrom(LocationStatus.Empty, LocationStatus.InReserved);
        MoveTo(LocationStatus.Occupied);
    }

    public void Block(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        IsBlocked = true;
        BlockReason = reason;
    }

    public void Unblock()
    {
        IsBlocked = false;
        BlockReason = null;
    }

    /// <summary>크레인 사양이 바뀌어 이동시간 순서가 달라졌을 때 구역을 다시 매긴다.</summary>
    public void ChangeZone(AbcClass zone) => Zone = zone;

    private void EnsureNotBlocked()
    {
        if (IsBlocked)
        {
            throw new InvalidOperationException($"셀 {LocationCode}은(는) 사용금지 상태입니다: {BlockReason}");
        }
    }

    // Occupied와 Empty는 두 경로로 도달할 수 있으므로 출발 상태까지 확인한다.
    private void MoveFrom(LocationStatus expected, LocationStatus next)
    {
        if (Status != expected)
        {
            throw new InvalidStateTransitionException($"셀 {LocationCode}", Status, next);
        }

        MoveTo(next);
    }

    private void MoveTo(LocationStatus next) => Status = Transitions.Move($"셀 {LocationCode}", Status, next);
}
