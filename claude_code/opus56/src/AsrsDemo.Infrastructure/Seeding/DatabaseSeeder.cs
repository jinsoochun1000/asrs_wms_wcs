using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AsrsDemo.Infrastructure.Seeding;

public sealed class DatabaseSeeder(
    IDbContextFactory<AsrsDbContext> contextFactory,
    IOptions<WarehouseLayout> layout,
    IOptions<CraneSpec> craneSpec,
    IOptions<DemoDataOptions> demoData,
    ILogger<DatabaseSeeder> logger)
{
    /// <summary>DB가 비어 있을 때만 초기 데이터를 넣는다. 한 트랜잭션으로 저장해 중간 상태가 남지 않는다.</summary>
    /// <returns>데이터를 새로 넣었으면 true.</returns>
    public async Task<bool> SeedIfEmptyAsync(CancellationToken ct)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        if (await db.Locations.AnyAsync(ct))
        {
            return false;
        }

        await AddDemoDataAsync(db, layout.Value, craneSpec.Value, ct);
        await db.UpsertSettingsAsync(
            [.. SettingRows.From(craneSpec.Value), .. SettingRows.From(new PolicySettings())], ct);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>업무 데이터를 모두 지우고 새 창고 구성의 초기 데이터를 넣는다. 저장된 크레인 사양과 정책은 유지한다.</summary>
    public async Task ResetAsync(WarehouseLayout newLayout, CancellationToken ct)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // 참조하는 쪽부터 지운다.
        await db.WmsToWcsMessages.ExecuteDeleteAsync(ct);
        await db.WcsToWmsMessages.ExecuteDeleteAsync(ct);
        await db.WorkTasks.ExecuteDeleteAsync(ct);
        await db.WorkOrderLines.ExecuteDeleteAsync(ct);
        await db.WorkOrders.ExecuteDeleteAsync(ct);
        await db.StockTransactions.ExecuteDeleteAsync(ct);
        await db.Pallets.ExecuteDeleteAsync(ct);
        await db.Locations.ExecuteDeleteAsync(ct);
        await db.Items.ExecuteDeleteAsync(ct);
        await db.Alarms.ExecuteDeleteAsync(ct);
        await db.CraneEventLogs.ExecuteDeleteAsync(ct);
        await db.Cranes.ExecuteDeleteAsync(ct);

        var spec = await db.LoadSettingsAsync<CraneSpec>(SettingRows.CraneSection, ct);
        await AddDemoDataAsync(db, newLayout, spec, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task AddDemoDataAsync(AsrsDbContext db, WarehouseLayout layout, CraneSpec spec, CancellationToken ct)
    {
        var options = demoData.Value;
        var data = DemoDataGenerator.Generate(layout, spec, options);
        db.AddRange(data.Items);
        db.AddRange(data.Locations);
        db.AddRange(data.Pallets);
        db.AddRange(data.Cranes);
        db.AddRange(data.Transactions);
        await db.UpsertSettingsAsync(
        [
            .. SettingRows.From(layout),
            new(SimulationTimeStore.Key, SimulationTimeStore.Format(options.BaseTime.UtcDateTime), "마지막 시뮬레이션 시각(UTC)"),
        ], ct);

        logger.LogInformation(
            "초기 데이터 생성: 품목 {Items}종, 셀 {Cells}개, 파렛트 {Pallets}개, 난수 시드 {Seed}",
            data.Items.Count, data.Locations.Count, data.Pallets.Count, options.RandomSeed);
    }
}
