using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Contracts.Stations;
using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Simulator;

/// <summary>크레인 밖에서 가상 창고에 일어나는 일: 작업자의 수작업과 시연용 이상.</summary>
public sealed class VirtualField(IReadOnlyList<ICraneDriver> cranes, VirtualWarehouse warehouse) : IFieldHandling, IFaultInjector
{
    public string? PlaceInCell(string lpn, double weightKg, int aisle, RackSide side, int bay, int level)
    {
        var address = new CellAddress(aisle, side, bay, level);
        if (warehouse.GetCell(address) is { } occupant)
        {
            return occupant.Lpn == lpn ? null : "셀에 다른 화물이 있어 넣을 수 없습니다.";
        }

        Remove(lpn, aisle);
        warehouse.PutCell(address, new Cargo(lpn, weightKg));
        return null;
    }

    public string? PlaceAtOutbound(string lpn, double weightKg, int aisle)
    {
        if (!warehouse.TryPutOutbound(aisle, new Cargo(lpn, weightKg)))
        {
            return "출고대 버퍼가 가득 찼습니다. 반출된 뒤 다시 시도하세요.";
        }

        Remove(lpn, aisle);
        return null;
    }

    public void TakeOffCrane(string lpn, int aisle) => GetCrane(aisle).TakeCargoByHand(lpn);

    public void Inject(int craneNo, string alarmCode)
    {
        if (alarmCode == CraneAlarmCodes.LinkLost)
        {
            GetCrane(craneNo).Disconnect();
        }
        else
        {
            GetCrane(craneNo).FailNextOperation(alarmCode);
        }
    }

    public void RestoreLink(int craneNo) => GetCrane(craneNo).Reconnect();

    private void Remove(string lpn, int aisle)
    {
        GetCrane(aisle).TakeCargoByHand(lpn);
        warehouse.RemoveInbound(aisle, lpn);
        warehouse.RemoveFromCells(lpn);
    }

    private VirtualCrane GetCrane(int craneNo) => (VirtualCrane)cranes.Single(c => c.CraneNo == craneNo);
}
