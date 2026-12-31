using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.Infrastructure.Settings;

public sealed record AllSettings(WarehouseLayout Layout, CraneSpec Crane, PolicySettings Policy);

public sealed class SettingsService(
    IDbContextFactory<AsrsDbContext> contextFactory,
    DatabaseSeeder seeder,
    SimulationTimeSaver timeSaver,
    ISimulationControl control,
    ILogger<SettingsService> logger)
{
    public async Task<AllSettings> LoadAsync(CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        return new AllSettings(
            await db.LoadSettingsAsync<WarehouseLayout>(SettingRows.WarehouseSection, ct),
            await db.LoadSettingsAsync<CraneSpec>(SettingRows.CraneSection, ct),
            await db.LoadSettingsAsync<PolicySettings>(SettingRows.PolicySection, ct));
    }

    /// <summary>정책을 저장한다. 다음 할당부터 바로 적용된다.</summary>
    public async Task SavePolicyAsync(PolicySettings policy, CancellationToken ct = default)
    {
        EnsureValid(policy.Validate());
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await db.UpsertSettingsAsync(SettingRows.From(policy), ct);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("정책 변경: 입고 {Putaway}, 출고 {Retrieval}", policy.Putaway, policy.Retrieval);
    }

    /// <summary>크레인 사양을 저장하고, 이동시간이 달라지므로 ABC 구역도 다시 매긴다. 크레인 동작에는 다시 시작한 뒤 적용된다.</summary>
    public async Task SaveCraneSpecAsync(CraneSpec spec, CancellationToken ct = default)
    {
        EnsureValid(spec.Validate());
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.UpsertSettingsAsync(SettingRows.From(spec), ct);

        var layout = await db.LoadSettingsAsync<WarehouseLayout>(SettingRows.WarehouseSection, ct);
        var zones = AbcZonePlanner.CreateLocations(layout, new TravelTimeCalculator(spec, layout))
            .ToDictionary(l => l.LocationCode, l => l.Zone);
        foreach (var location in await db.Locations.ToListAsync(ct))
        {
            location.ChangeZone(zones[location.LocationCode]);
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        logger.LogInformation("크레인 사양을 변경했습니다. 다시 시작하면 적용됩니다");
    }

    /// <summary>
    /// 창고 구성을 바꾸고 모든 업무 데이터를 초기 데이터로 되돌린다. 크레인 사양과 정책은 유지한다.
    /// 실행 중인 시뮬레이터는 이전 구성을 쓰고 있으므로 호출한 뒤 프로그램을 다시 시작해야 한다.
    /// </summary>
    public async Task ChangeLayoutAsync(WarehouseLayout layout, CancellationToken ct = default)
    {
        EnsureValid(layout.Validate());

        // 지우는 동안 크레인과 자동 오더가 새 데이터를 만들지 않도록 시계를 멈춘다.
        var wasPaused = control.IsPaused;
        control.Pause();
        // 이전 시뮬레이션 시각이 초기화된 시각을 덮어쓰지 않게 한다.
        timeSaver.Disable();
        try
        {
            await seeder.ResetAsync(layout, ct);
        }
        catch
        {
            timeSaver.Enable();
            if (!wasPaused)
            {
                control.Resume();
            }

            throw;
        }

        logger.LogWarning("창고 구성을 바꾸고 데이터를 초기화했습니다: {Cells}셀", layout.TotalCells);
    }

    /// <summary>창고 구성은 그대로 두고 모든 업무 데이터를 초기 데이터로 되돌린다. 호출한 뒤 프로그램을 다시 시작해야 한다.</summary>
    public async Task ResetDataAsync(CancellationToken ct = default) =>
        await ChangeLayoutAsync((await LoadAsync(ct)).Layout, ct);

    private static void EnsureValid(IReadOnlyList<string> errors)
    {
        if (errors.Count > 0)
        {
            throw new BusinessRuleException(string.Join(" ", errors));
        }
    }
}
