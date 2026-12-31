using AsrsDemo.Domain.Tasks;

namespace AsrsDemo.Wcs.Dispatching;

/// <summary>크레인이 다음에 할 작업을 고르는 정책(6.3).</summary>
public interface IDispatchPolicy
{
    /// <returns>고른 작업. 후보가 없으면 null.</returns>
    WorkTask? Select(IEnumerable<WorkTask> candidates, DateTime now);
}

/// <summary>유효 우선순위 = 오더 우선순위 + 대기시간(분) × 0.2. 같으면 먼저 만든 작업부터 한다.</summary>
public sealed class PriorityDispatchPolicy : IDispatchPolicy
{
    private const double PriorityPerWaitingMinute = 0.2;

    public static double GetEffectivePriority(WorkTask task, DateTime now) =>
        task.Priority + ((now - task.CreatedAt).TotalMinutes * PriorityPerWaitingMinute);

    public WorkTask? Select(IEnumerable<WorkTask> candidates, DateTime now) =>
        candidates
            .OrderByDescending(t => GetEffectivePriority(t, now))
            .ThenBy(t => t.CreatedAt)
            .ThenBy(t => t.TaskNo, StringComparer.Ordinal)
            .FirstOrDefault();
}
