using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Simulator;

public sealed record Cargo(string Lpn, double WeightKg);

public readonly record struct CellAddress(int Aisle, RackSide Side, int Bay, int Level);

/// <summary>
/// 실제 창고에 놓인 화물. DB의 재고(장부)와 별개라서, 둘이 어긋나면 크레인이 이중입고·공출고를 감지한다.
/// </summary>
public sealed class VirtualWarehouse(WarehouseLayout layout)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<CellAddress, Cargo> _cells = [];
    private readonly Dictionary<int, Queue<Cargo>> _inbound = CreateStations(layout);
    private readonly Dictionary<int, Queue<Cargo>> _outbound = CreateStations(layout);

    /// <summary>출고대에 화물이 놓일 때마다 동 번호를 알린다.</summary>
    public event Action<int>? OutboundPlaced;

    public Cargo? GetCell(CellAddress address)
    {
        lock (_lock)
        {
            return _cells.GetValueOrDefault(address);
        }
    }

    public void PutCell(CellAddress address, Cargo cargo)
    {
        lock (_lock)
        {
            if (!_cells.TryAdd(address, cargo))
            {
                throw new InvalidOperationException($"{address}에 이미 화물 {_cells[address].Lpn}이(가) 있습니다.");
            }
        }
    }

    public Cargo TakeCell(CellAddress address)
    {
        lock (_lock)
        {
            return _cells.Remove(address, out var cargo)
                ? cargo
                : throw new InvalidOperationException($"{address}에 화물이 없습니다.");
        }
    }

    /// <summary>어느 셀에 있든 치운다. 없으면 아무 일도 하지 않는다.</summary>
    public void RemoveFromCells(string lpn)
    {
        lock (_lock)
        {
            foreach (var address in _cells.Where(c => c.Value.Lpn == lpn).Select(c => c.Key).ToList())
            {
                _cells.Remove(address);
            }
        }
    }

    /// <summary>입고대 맨 앞 화물의 실제 무게를 바꾼다. 장부의 무게는 그대로다.</summary>
    public void ReweighInbound(int aisle, double weightKg)
    {
        lock (_lock)
        {
            _inbound[aisle] = new Queue<Cargo>(_inbound[aisle].Select((c, i) => i == 0 ? c with { WeightKg = weightKg } : c));
        }
    }

    public IReadOnlyList<Cargo> GetInbound(int aisle) => Snapshot(_inbound, aisle);

    public IReadOnlyList<Cargo> GetOutbound(int aisle) => Snapshot(_outbound, aisle);

    /// <returns>버퍼가 가득 차 놓지 못했으면 false.</returns>
    public bool TryPutInbound(int aisle, Cargo cargo) => TryPut(_inbound, aisle, cargo);

    /// <returns>버퍼가 가득 차 놓지 못했으면 false.</returns>
    public bool TryPutOutbound(int aisle, Cargo cargo)
    {
        if (!TryPut(_outbound, aisle, cargo))
        {
            return false;
        }

        OutboundPlaced?.Invoke(aisle);
        return true;
    }

    /// <summary>먼저 도착한 화물부터 꺼낸다. 비어 있으면 null.</summary>
    public Cargo? TakeInbound(int aisle) => Take(_inbound, aisle);

    /// <summary>차례와 관계없이 입고대에서 치운다. 없으면 아무 일도 하지 않는다.</summary>
    public void RemoveInbound(int aisle, string lpn)
    {
        lock (_lock)
        {
            _inbound[aisle] = new Queue<Cargo>(_inbound[aisle].Where(c => c.Lpn != lpn));
        }
    }

    /// <summary>먼저 놓인 화물부터 꺼낸다. 비어 있으면 null.</summary>
    public Cargo? TakeOutbound(int aisle) => Take(_outbound, aisle);

    public bool IsOutboundFull(int aisle) => GetOutbound(aisle).Count >= layout.StationBufferCapacity;

    private IReadOnlyList<Cargo> Snapshot(Dictionary<int, Queue<Cargo>> stations, int aisle)
    {
        lock (_lock)
        {
            return [.. stations[aisle]];
        }
    }

    private bool TryPut(Dictionary<int, Queue<Cargo>> stations, int aisle, Cargo cargo)
    {
        lock (_lock)
        {
            if (stations[aisle].Count >= layout.StationBufferCapacity)
            {
                return false;
            }

            stations[aisle].Enqueue(cargo);
            return true;
        }
    }

    private Cargo? Take(Dictionary<int, Queue<Cargo>> stations, int aisle)
    {
        lock (_lock)
        {
            return stations[aisle].TryDequeue(out var cargo) ? cargo : null;
        }
    }

    private static Dictionary<int, Queue<Cargo>> CreateStations(WarehouseLayout layout) =>
        Enumerable.Range(1, layout.Aisles).ToDictionary(aisle => aisle, _ => new Queue<Cargo>());
}
