using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Wms.Policies;

/// <summary>출고할 수 있는 재고 하나.</summary>
public sealed record RetrievalCandidate(Pallet Pallet, Location Cell);

/// <summary>출고 재고 할당 정책(6.2).</summary>
public interface IRetrievalPolicy
{
    RetrievalPolicyType Type { get; }

    /// <summary>오더 행마다 로트를 지정해야 하면 true.</summary>
    bool RequiresLot { get; }

    /// <param name="candidates">공통 필터를 통과한 재고. 행에 로트가 지정됐으면 그 로트만 들어 있다.</param>
    /// <returns>고른 재고. 후보가 없으면 null.</returns>
    RetrievalCandidate? Select(IEnumerable<RetrievalCandidate> candidates, PolicyContext context);
}

/// <summary>1순위 기준만 정책마다 다르고, 같을 때 고르는 순서는 모두 같다.</summary>
public abstract class RetrievalPolicy : IRetrievalPolicy
{
    public abstract RetrievalPolicyType Type { get; }

    public virtual bool RequiresLot => false;

    public RetrievalCandidate? Select(IEnumerable<RetrievalCandidate> candidates, PolicyContext context) =>
        candidates
            .OrderBy(c => GetPrimaryKey(c, context))
            .ThenBy(c => context.GetLoad(c.Cell.Aisle).PendingTasks)
            .ThenBy(c => c.Pallet.InboundAt)
            .ThenBy(c => CellOrdering.Rounded(context.GetTravelSeconds(c.Cell)))
            .ThenBy(c => c.Pallet.Lpn, StringComparer.Ordinal)
            .FirstOrDefault();

    /// <summary>작을수록 먼저 나간다.</summary>
    protected abstract double GetPrimaryKey(RetrievalCandidate candidate, PolicyContext context);

    protected static double ToSeconds(DateTime time) => (time - DateTime.UnixEpoch).TotalSeconds;

    protected static double GetInboundSeconds(RetrievalCandidate candidate) =>
        ToSeconds(candidate.Pallet.InboundAt
            ?? throw new InvalidOperationException($"파렛트 {candidate.Pallet.Lpn}에 입고일시가 없습니다."));
}

public sealed class FifoRetrievalPolicy : RetrievalPolicy
{
    public override RetrievalPolicyType Type => RetrievalPolicyType.Fifo;

    protected override double GetPrimaryKey(RetrievalCandidate candidate, PolicyContext context) => GetInboundSeconds(candidate);
}

public sealed class FefoRetrievalPolicy : RetrievalPolicy
{
    public override RetrievalPolicyType Type => RetrievalPolicyType.Fefo;

    protected override double GetPrimaryKey(RetrievalCandidate candidate, PolicyContext context) =>
        candidate.Pallet.ExpireDate is { } expireDate ? ToSeconds(expireDate) : double.MaxValue;
}

public sealed class LifoRetrievalPolicy : RetrievalPolicy
{
    public override RetrievalPolicyType Type => RetrievalPolicyType.Lifo;

    protected override double GetPrimaryKey(RetrievalCandidate candidate, PolicyContext context) => -GetInboundSeconds(candidate);
}

public sealed class NearestRetrievalPolicy : RetrievalPolicy
{
    public override RetrievalPolicyType Type => RetrievalPolicyType.Nearest;

    protected override double GetPrimaryKey(RetrievalCandidate candidate, PolicyContext context) =>
        CellOrdering.Rounded(context.GetTravelSeconds(candidate.Cell));
}

/// <summary>지정 로트만 할당한다. 로트 안에서는 먼저 들어온 순이다.</summary>
public sealed class LotSpecifiedRetrievalPolicy : RetrievalPolicy
{
    public override RetrievalPolicyType Type => RetrievalPolicyType.LotSpecified;

    public override bool RequiresLot => true;

    protected override double GetPrimaryKey(RetrievalCandidate candidate, PolicyContext context) => GetInboundSeconds(candidate);
}
