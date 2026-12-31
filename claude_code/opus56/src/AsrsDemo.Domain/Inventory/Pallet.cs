using AsrsDemo.Domain.Common;

namespace AsrsDemo.Domain.Inventory;

public sealed class Pallet : IVersioned
{
    private static readonly StateTransitions<PalletPositionType> Transitions = new(new Dictionary<PalletPositionType, PalletPositionType[]>
    {
        [PalletPositionType.Expected] = [PalletPositionType.InboundStation, PalletPositionType.Returned],
        [PalletPositionType.InboundStation] = [PalletPositionType.Crane, PalletPositionType.Returned],
        [PalletPositionType.Crane] = [PalletPositionType.Rack, PalletPositionType.OutboundStation, PalletPositionType.Returned],
        [PalletPositionType.Rack] = [PalletPositionType.Crane],
        [PalletPositionType.OutboundStation] = [PalletPositionType.Shipped],
    });

    public Pallet(string lpn, string itemCode, string lotNo, int qty, double weight, DateTime? expireDate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lpn);
        ArgumentException.ThrowIfNullOrWhiteSpace(itemCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(lotNo);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(qty);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(weight);
        Lpn = lpn;
        ItemCode = itemCode;
        LotNo = lotNo;
        Qty = qty;
        Weight = weight;
        ExpireDate = expireDate;
    }

    public string Lpn { get; private set; }
    public string ItemCode { get; private set; }
    public string LotNo { get; private set; }

    /// <summary>낱개 수량.</summary>
    public int Qty { get; private set; }

    /// <summary>총중량(kg).</summary>
    public double Weight { get; private set; }

    /// <summary>처음 랙에 적재된 시각. 재배치해도 바뀌지 않아 FIFO 순서가 유지된다.</summary>
    public DateTime? InboundAt { get; private set; }

    public DateTime? ExpireDate { get; private set; }
    public bool HoldFlag { get; private set; }

    /// <summary>랙에 있을 때만 값이 있다.</summary>
    public string? LocationCode { get; private set; }

    public PalletPositionType PositionType { get; private set; } = PalletPositionType.Expected;
    public int Version { get; private set; }

    public void ArriveAtInboundStation() => MoveTo(PalletPositionType.InboundStation);

    public void MoveOntoCrane()
    {
        MoveTo(PalletPositionType.Crane);
        LocationCode = null;
    }

    public void StoreInRack(string locationCode, DateTime now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(locationCode);
        MoveTo(PalletPositionType.Rack);
        LocationCode = locationCode;
        InboundAt ??= now;
    }

    public void ArriveAtOutboundStation() => MoveTo(PalletPositionType.OutboundStation);

    public void Ship() => MoveTo(PalletPositionType.Shipped);

    public void Return() => MoveTo(PalletPositionType.Returned);

    public void SetHold(bool hold) => HoldFlag = hold;

    private void MoveTo(PalletPositionType next) => PositionType = Transitions.Move($"파렛트 {Lpn}", PositionType, next);
}
