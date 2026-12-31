using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Contracts.Stations;
using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Simulator;

/// <summary>가상 입출고대. 부른 파렛트는 바로 도착하고, 출고대에서는 가상 지게차가 20초마다 하나씩 반출한다.</summary>
public sealed class VirtualStations : IStationDriver
{
    private static readonly TimeSpan ForkliftInterval = TimeSpan.FromSeconds(20);

    private readonly WarehouseLayout _layout;
    private readonly VirtualWarehouse _warehouse;
    private readonly ISimulationClock _clock;
    private readonly Lock _lock = new();
    private readonly HashSet<int> _busyForklifts = [];

    public VirtualStations(WarehouseLayout layout, VirtualWarehouse warehouse, ISimulationClock clock)
    {
        _layout = layout;
        _warehouse = warehouse;
        _clock = clock;
        warehouse.OutboundPlaced += CallForklift;
    }

    public event EventHandler<PalletShippedEvent>? PalletShipped;

    public int BufferCapacity => _layout.StationBufferCapacity;

    public IReadOnlyList<string> GetInbound(int aisle) => [.. _warehouse.GetInbound(aisle).Select(c => c.Lpn)];

    public IReadOnlyList<string> GetOutbound(int aisle) => [.. _warehouse.GetOutbound(aisle).Select(c => c.Lpn)];

    public bool TryCallInbound(int aisle, string lpn, double weightKg) => _warehouse.TryPutInbound(aisle, new Cargo(lpn, weightKg));

    public void ReturnInbound(int aisle, string lpn) => _warehouse.RemoveInbound(aisle, lpn);

    private void CallForklift(int aisle)
    {
        lock (_lock)
        {
            if (_busyForklifts.Add(aisle))
            {
                ScheduleShipment(aisle);
            }
        }
    }

    private void ScheduleShipment(int aisle) => _clock.Schedule(_clock.UtcNow + ForkliftInterval, () =>
    {
        var cargo = _warehouse.TakeOutbound(aisle);
        lock (_lock)
        {
            if (_warehouse.GetOutbound(aisle).Count > 0)
            {
                ScheduleShipment(aisle);
            }
            else
            {
                _busyForklifts.Remove(aisle);
            }
        }

        if (cargo is not null)
        {
            PalletShipped?.Invoke(this, new PalletShippedEvent(aisle, cargo.Lpn, _clock.UtcNow));
        }

        return Task.CompletedTask;
    });
}
