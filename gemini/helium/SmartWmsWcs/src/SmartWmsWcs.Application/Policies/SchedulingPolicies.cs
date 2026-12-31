using SmartWmsWcs.Domain.Entities;
using SmartWmsWcs.Domain.Enums;
using SmartWmsWcs.Domain.Interfaces;
using SmartWmsWcs.Domain.Models;

namespace SmartWmsWcs.Application.Policies;

/// <summary>
/// Single Command (SC): 단건 처리 후 포트/원점 복귀, FIFO 큐 순서대로 수행
/// </summary>
public sealed class SingleCommandSchedulingPolicy : ISchedulingPolicy
{
    public SchedulingPolicyType PolicyType => SchedulingPolicyType.SingleCommand;

    public WcsTask? SelectNextTask(
        CraneStatus crane,
        IReadOnlyCollection<WcsTask> queuedTasksInAisle,
        WarehouseConfig config,
        WcsTask? justCompletedTask,
        DateTime now)
    {
        return queuedTasksInAisle
            .OrderBy(t => t.Priority)
            .ThenBy(t => t.CreatedAt)
            .FirstOrDefault();
    }
}

/// <summary>
/// Dual Command (DC): 입고 완료 직후 빈 포크로 복귀하지 않고 가장 가까운 출고 셀로 바로 이동해 연속 수행
/// </summary>
public sealed class DualCommandSchedulingPolicy : ISchedulingPolicy
{
    public SchedulingPolicyType PolicyType => SchedulingPolicyType.DualCommand;

    public WcsTask? SelectNextTask(
        CraneStatus crane,
        IReadOnlyCollection<WcsTask> queuedTasksInAisle,
        WarehouseConfig config,
        WcsTask? justCompletedTask,
        DateTime now)
    {
        if (queuedTasksInAisle.Count == 0) return null;

        if (justCompletedTask is { TaskType: WcsTaskType.Inbound })
        {
            var nearestOutbound = queuedTasksInAisle
                .Where(t => t.TaskType == WcsTaskType.Outbound)
                .OrderBy(t => Kinematics.CalculateTravelTime(
                    crane.CurrentBay, crane.CurrentLevel,
                    t.SourceBay, t.SourceLevel, config))
                .FirstOrDefault();

            if (nearestOutbound is not null)
            {
                nearestOutbound.IsDualCommandPair = true;
                return nearestOutbound;
            }
        }

        // 대기 중이면 현재 위치에서 가장 가까운 작업 또는 입고 작업 우선
        return queuedTasksInAisle
            .OrderBy(t => t.Priority)
            .ThenBy(t => Kinematics.CalculateTravelTime(
                crane.CurrentBay, crane.CurrentLevel,
                t.SourceBay, t.SourceLevel, config))
            .FirstOrDefault();
    }
}

/// <summary>
/// Aging (기아 방지): 일정 시간(기본 60초) 이상 대기한 작업에 높은 가중치를 부여
/// </summary>
public sealed class AgingSchedulingPolicy : ISchedulingPolicy
{
    public SchedulingPolicyType PolicyType => SchedulingPolicyType.Aging;

    public WcsTask? SelectNextTask(
        CraneStatus crane,
        IReadOnlyCollection<WcsTask> queuedTasksInAisle,
        WarehouseConfig config,
        WcsTask? justCompletedTask,
        DateTime now)
    {
        if (queuedTasksInAisle.Count == 0) return null;

        return queuedTasksInAisle
            .OrderByDescending(t =>
            {
                double waitSeconds = Math.Max(0, (now - t.CreatedAt).TotalSeconds);
                double agingBoost = waitSeconds >= config.AgingThresholdSeconds
                    ? 100.0 + (waitSeconds - config.AgingThresholdSeconds) * 2.0
                    : waitSeconds * 0.5;
                double basePriority = (10 - t.Priority) * 3.0;
                double travelPenalty = Kinematics.CalculateTravelTime(
                    crane.CurrentBay, crane.CurrentLevel,
                    t.SourceBay, t.SourceLevel, config) * 0.8;
                return agingBoost + basePriority - travelPenalty;
            })
            .FirstOrDefault();
    }
}
