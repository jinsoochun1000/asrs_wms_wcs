using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Wcs.Dispatching;

/// <summary>복합 동작으로 묶은 입고와 출고. 입고를 먼저 한다.</summary>
public sealed record TaskPair(string InboundTaskNo, string OutboundTaskNo);

/// <param name="Task">지금 시작할 작업.</param>
/// <param name="NextTaskNo">이어서 할 출고 작업. 묶지 않으면 null.</param>
/// <param name="CompletesPair">앞에서 묶어 둔 출고를 이제 시작하는 것이면 true.</param>
public sealed record DispatchPlan(WorkTask Task, string? NextTaskNo = null, bool CompletesPair = false);

/// <summary>
/// 다음에 할 작업을 고르고, 입고와 출고가 모두 기다리면 입고대 → 입고 셀 → 출고 셀 → 출고대 한 사이클로 묶는다(6.3).
/// </summary>
public sealed class CycleDispatcher(IDispatchPolicy policy, TravelTimeCalculator travelTime)
{
    // 가까운 출고만 계속 골라 먼 출고가 밀리지 않도록, 유효 우선순위 차이가 이보다 작은 출고끼리만 거리를 비교한다.
    private const double ComparablePriorityGap = 1.0;

    /// <param name="queued">이 크레인의 대기 작업 전부.</param>
    /// <param name="canStart">버퍼와 입고대 순서로 볼 때 지금 시작할 수 있는지.</param>
    /// <param name="pair">방금 입고를 끝낸 묶음. 없으면 null.</param>
    /// <returns>시작할 수 있는 작업이 없으면 null.</returns>
    public DispatchPlan? Plan(
        IReadOnlyList<WorkTask> queued, Func<WorkTask, bool> canStart, TaskPair? pair, bool isPairingEnabled, DateTime now)
    {
        // 입출고가 하나라도 기다리면, 지금 시작할 수 없더라도 재배치를 새로 시작하지 않는다(5.3).
        var hasOrders = queued.Any(t => t.TaskType != WorkTaskType.Relocation);
        var startable = queued.Where(t => (!hasOrders || t.TaskType != WorkTaskType.Relocation) && canStart(t)).ToList();
        if (pair is not null
            && startable.Find(t => t.TaskNo == pair.OutboundTaskNo) is { } paired
            && (IsUrgent(paired) || !startable.Exists(IsUrgent)))
        {
            return new DispatchPlan(paired, CompletesPair: true);
        }

        if (policy.Select(startable, now) is not { } first)
        {
            return null;
        }

        // 입고대에서는 맨 앞 파렛트만 실을 수 있어 시작할 수 있는 입고는 많아야 하나다.
        if (!isPairingEnabled || startable.Find(t => t.TaskType == WorkTaskType.Inbound) is not { } inbound)
        {
            return new DispatchPlan(first);
        }

        var outbounds = startable.Where(t => t.TaskType == WorkTaskType.Outbound).ToList();
        if (outbounds.Exists(IsUrgent))
        {
            // 긴급 출고를 입고 뒤로 미루지 않는다. 입고가 먼저 할 차례일 때만 긴급 출고를 바로 뒤에 붙인다.
            if (first != inbound)
            {
                return new DispatchPlan(first);
            }

            outbounds.RemoveAll(t => !IsUrgent(t));
        }

        if (outbounds.Count == 0)
        {
            return new DispatchPlan(first);
        }

        double GetPriority(WorkTask task) => PriorityDispatchPolicy.GetEffectivePriority(task, now);
        var limit = outbounds.Max(GetPriority) - ComparablePriorityGap;
        var from = Location.ParsePosition(inbound.ToPos);
        var second = outbounds
            .Where(t => GetPriority(t) >= limit)
            .OrderBy(t => Math.Round(travelTime.GetTravelSeconds(from, Location.ParsePosition(t.FromPos)), 9))
            .ThenByDescending(GetPriority)
            .ThenBy(t => t.TaskNo, StringComparer.Ordinal)
            .First();
        return new DispatchPlan(inbound, second.TaskNo);
    }

    private static bool IsUrgent(WorkTask task) => task.Priority == WorkOrder.MaxPriority;
}
