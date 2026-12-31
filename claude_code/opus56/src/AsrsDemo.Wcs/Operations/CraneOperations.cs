using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Wcs.Alarms;
using AsrsDemo.Wcs.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.Wcs.Operations;

/// <summary>조작을 시뮬레이션 시계 위에서 실행해 자동 작업의 처리와 겹치지 않게 한다. 비상정지만은 기다리지 않는다.</summary>
internal sealed class CraneOperations(
    CraneFleet fleet,
    IDbContextFactory<AsrsDbContext> contextFactory,
    ISimulationClock clock,
    ISimulationControl control,
    ILogger<CraneOperations> logger) : ICraneOperations
{
    private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(5);

    public bool IsEmergencyStopped => fleet.IsEmergencyStopped;

    public CraneActivity GetActivity(int craneNo) => fleet.Get(craneNo).GetActivity();

    public Task<bool> ChangeModeAsync(int craneNo, CraneMode mode) =>
        RunOnClockAsync(() => fleet.Get(craneNo).ChangeModeAsync(mode));

    public Task MoveManuallyAsync(int craneNo, int bay, int level) =>
        RunOnClockAsync(() => fleet.Get(craneNo).MoveManuallyAsync(bay, level));

    public Task HandleCargoManuallyAsync(int craneNo, CraneCommandType type, RackSide side) =>
        RunOnClockAsync(() => fleet.Get(craneNo).HandleCargoManuallyAsync(type, side));

    public async Task EmergencyStopAsync()
    {
        if (!await fleet.StopAllAsync())
        {
            return;
        }

        logger.LogCritical("비상정지: 모든 크레인을 멈췄습니다");
        await SaveAsync(async db =>
        {
            var now = clock.UtcNow;
            db.RaiseAlarm(CraneAlarmCodes.EmergencyStop, craneNo: null, taskNo: null, now);
            // 일시정지 중에는 크레인 이벤트가 처리되지 않으므로, 이대로 종료해도 멈춘 상태가 남도록 바로 저장한다.
            foreach (var crane in await db.Cranes.ToListAsync())
            {
                var position = fleet.Get(crane.CraneNo).Position;
                crane.Synchronize(CraneState.EStop, position);
                db.Add(new CraneEventLog(crane.CraneNo, CraneState.EStop, position.Bay, position.Level, crane.CurrentTaskNo, now));
            }
        });
    }

    public async Task ReleaseEmergencyStopAsync()
    {
        if (!fleet.ReleaseEmergencyStop())
        {
            return;
        }

        logger.LogWarning("비상정지 해제: 크레인을 리셋해야 다시 움직입니다");
        await SaveAsync(db => db.RecordActionAsync(CraneAlarmCodes.EmergencyStop, craneNo: null, "비상정지 해제"));
    }

    public Task ResetAsync(int craneNo) => RunOnClockAsync(async () =>
    {
        if (fleet.IsEmergencyStopped)
        {
            throw new BusinessRuleException("비상정지를 먼저 해제하세요.");
        }

        await fleet.Get(craneNo).ResetAsync();
        return true;
    });

    public Task RecoverTaskAsync(int craneNo, string taskNo, TaskRecovery recovery) =>
        RunOnClockAsync(() => fleet.Get(craneNo).RecoverTaskAsync(taskNo, recovery));

    private async Task SaveAsync(Func<AsrsDbContext, Task> change)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await change(db);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    private async Task<bool> RunOnClockAsync(Func<Task<bool>> operation)
    {
        if (control.IsPaused)
        {
            throw new BusinessRuleException("일시정지 중에는 크레인을 조작할 수 없습니다. 먼저 재개하세요.");
        }

        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        // 실행을 시작하는 쪽과 포기하는 쪽 중 먼저 1로 바꾼 쪽만 진행한다.
        var claimed = 0;
        using var scheduled = clock.Schedule(clock.UtcNow, async () =>
        {
            if (Interlocked.Exchange(ref claimed, 1) != 0)
            {
                return;
            }

            try
            {
                completion.TrySetResult(await operation());
            }
            catch (CraneUnreachableException ex)
            {
                completion.TrySetException(new BusinessRuleException(ex.Message));
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        });
        try
        {
            return await completion.Task.WaitAsync(ResponseTimeout);
        }
        catch (TimeoutException)
        {
            // 이미 시작한 조작은 되돌릴 수 없으므로 실패로 알리지 않고 결과를 기다린다.
            if (Interlocked.Exchange(ref claimed, 1) != 0)
            {
                return await completion.Task;
            }

            throw new BusinessRuleException("시뮬레이션이 응답하지 않아 조작하지 못했습니다. 일시정지 상태인지 확인하세요.");
        }
    }
}
