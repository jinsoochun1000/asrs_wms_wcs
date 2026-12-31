namespace AsrsDemo.Contracts.Stations;

/// <summary>WCS가 입고대·출고대를 다루는 통로. 시뮬레이터가 구현하며 추후 PLC 드라이버로 교체할 수 있다.</summary>
public interface IStationDriver
{
    /// <summary>입고대와 출고대 각각이 담을 수 있는 파렛트 수.</summary>
    int BufferCapacity { get; }

    /// <summary>입고대에 있는 LPN. 크레인은 맨 앞 파렛트부터 싣는다.</summary>
    IReadOnlyList<string> GetInbound(int aisle);

    /// <summary>출고대에 있는 LPN. 맨 앞 파렛트부터 반출된다.</summary>
    IReadOnlyList<string> GetOutbound(int aisle);

    /// <summary>입고할 파렛트를 입고대로 불러온다.</summary>
    /// <returns>버퍼가 가득 차 부르지 못했으면 false.</returns>
    bool TryCallInbound(int aisle, string lpn, double weightKg);

    /// <summary>입고대의 파렛트를 돌려보낸다. 이미 없으면 아무 일도 하지 않는다.</summary>
    void ReturnInbound(int aisle, string lpn);

    /// <summary>출고대의 파렛트가 반출됐을 때 알린다.</summary>
    event EventHandler<PalletShippedEvent>? PalletShipped;
}

public sealed record PalletShippedEvent(int Aisle, string Lpn, DateTime OccurredAtUtc);
