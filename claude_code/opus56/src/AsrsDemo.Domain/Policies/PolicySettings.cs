namespace AsrsDemo.Domain.Policies;

/// <summary>입고 로케이션 할당 정책(6.1).</summary>
public enum PutawayPolicyType
{
    Nearest,
    AisleBalance,
    AbcZone,
    Weighted,
}

/// <summary>출고 재고 할당 정책(6.2).</summary>
public enum RetrievalPolicyType
{
    Fifo,
    Fefo,
    Lifo,
    Nearest,
    LotSpecified,
}

/// <summary>할 일이 없는 크레인이 기다리는 위치(6.3).</summary>
public enum IdlePositionType
{
    Stay,
    Station,
    Center,
}

/// <summary>할당 정책과 가중치. 바꾸면 이후에 할당되는 작업부터 적용된다.</summary>
public sealed class PolicySettings
{
    public PutawayPolicyType Putaway { get; set; } = PutawayPolicyType.Weighted;
    public RetrievalPolicyType Retrieval { get; set; } = RetrievalPolicyType.Fifo;

    public IdlePositionType IdlePosition { get; set; } = IdlePositionType.Stay;

    /// <summary>같은 동의 입고와 출고를 한 사이클로 묶는다(6.3).</summary>
    public bool DualCommand { get; set; } = true;

    /// <summary>크레인이 쉴 때 A급 품목을 입출고대 가까운 셀로 옮긴다(5.3).</summary>
    public bool Relocation { get; set; }

    /// <summary>동마다 비워 두는 최소 공셀 수.</summary>
    public int MinEmptyCellsPerAisle { get; set; } = 2;

    public double TravelTimeWeight { get; set; } = 0.30;
    public double PendingTaskWeight { get; set; } = 0.20;
    public double FillRateWeight { get; set; } = 0.10;
    public double ZoneMismatchWeight { get; set; } = 0.20;
    public double ItemConcentrationWeight { get; set; } = 0.10;
    public double HeavyHighWeight { get; set; } = 0.10;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (MinEmptyCellsPerAisle < 0)
        {
            errors.Add("동별 최소 공셀 수는 0 이상이어야 합니다.");
        }

        double[] weights =
            [TravelTimeWeight, PendingTaskWeight, FillRateWeight, ZoneMismatchWeight, ItemConcentrationWeight, HeavyHighWeight];
        if (weights.Any(w => !double.IsFinite(w) || w < 0))
        {
            errors.Add("가중치는 0 이상이어야 합니다.");
        }
        else if (weights.Sum() == 0)
        {
            errors.Add("가중치 중 하나는 0보다 커야 합니다.");
        }

        return errors;
    }
}
