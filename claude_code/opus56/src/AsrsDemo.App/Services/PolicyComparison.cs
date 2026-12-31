using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Infrastructure.Seeding;
using AsrsDemo.Infrastructure.Settings;
using AsrsDemo.Simulator;
using AsrsDemo.Wcs;
using AsrsDemo.Wcs.Operations;
using AsrsDemo.Wms;
using AsrsDemo.Wms.Demo;
using AsrsDemo.Wms.Integrity;
using AsrsDemo.Wms.Kpi;
using AsrsDemo.Wms.Orders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Serilog;

namespace AsrsDemo.App.Services;

public sealed record ComparisonOptions(int OrderCount, int OrdersPerHour, double InboundRatio)
{
    public const int MaxOrders = 500;

    public static ComparisonOptions Default { get; } = new(100, 400, 0.5);
}

public sealed record PolicyVariant(
    string Name, PutawayPolicyType Putaway, RetrievalPolicyType Retrieval, bool DualCommand, bool Relocation);

/// <param name="Utilization">크레인 가동률의 평균(0~1).</param>
/// <param name="Unallocated">빈 셀이나 재고가 없어 처리하지 못한 오더.</param>
/// <param name="Duration">첫 오더부터 마지막 작업 완료까지의 시뮬레이션 시간.</param>
public sealed record ComparisonResult(
    PolicyVariant Variant, KpiValues Kpi, double Utilization, int Unallocated, TimeSpan Duration, IReadOnlyList<IntegrityCheck> Integrity);

/// <summary>
/// 정책 비교(13장): 현재 재고를 메모리로 복사하고, 정책마다 같은 오더 목록을 화면 없이 끝까지 처리해 KPI를 구한다.
/// 운영 DB는 읽기만 한다. WMS·WCS·가상 크레인은 운영과 같은 코드를 따로 띄운 것이다.
/// </summary>
public sealed class PolicyComparison(
    IDbContextFactory<AsrsDbContext> operatingDatabase,
    IOptions<WarehouseLayout> layout,
    IOptions<CraneSpec> craneSpec,
    IOptions<DemoDataOptions> demoData)
{
    public const int MinVariants = 2;
    public const int MaxVariants = 4;

    private const int Priority = 5;

    private static readonly TimeSpan Step = TimeSpan.FromSeconds(1);

    // 정상이면 도달하지 않는다. 처리가 멈췄을 때 끝없이 돌지 않게 한다.
    private static readonly TimeSpan MaxIdleTime = TimeSpan.FromHours(1);

    /// <param name="progress">전체 진행률(0~1).</param>
    public async Task<IReadOnlyList<ComparisonResult>> RunAsync(
        ComparisonOptions options, IReadOnlyList<PolicyVariant> variants, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var orderSettings = new AutoOrderSettings(options.OrdersPerHour, options.InboundRatio, AbcRatio.Default);
        Validate(options, orderSettings, variants);

        using var initial = new InMemoryDatabase();
        IReadOnlyList<PlannedOrder> plan;
        await using (var source = await operatingDatabase.CreateDbContextAsync(ct))
        await using (var target = await initial.ContextFactory.CreateDbContextAsync(ct))
        {
            await WarehouseSnapshot.CopyStockAsync(source, target, ct);
            plan = await OrderPlan.CreateAsync(
                target, options.OrderCount, orderSettings, demoData.Value.RandomSeed, await target.GetSimulationTimeAsync(ct), ct);
        }

        var done = new int[variants.Count];
        void Report(int index, int finished)
        {
            Volatile.Write(ref done[index], finished);
            progress?.Report((double)done.Sum() / (plan.Count * variants.Count));
        }

        // 운영 중인 화면이 느려지지 않도록 CPU의 절반만 쓴다.
        var results = new ComparisonResult[variants.Count];
        await Parallel.ForAsync(
            0,
            variants.Count,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2), CancellationToken = ct },
            async (i, token) => results[i] = await RunVariantAsync(initial, variants[i], plan, finished => Report(i, finished), token));
        return results;
    }

    private static void Validate(ComparisonOptions options, AutoOrderSettings orderSettings, IReadOnlyList<PolicyVariant> variants)
    {
        if (options.OrderCount is < 1 or > ComparisonOptions.MaxOrders)
        {
            throw new BusinessRuleException($"오더 수는 1~{ComparisonOptions.MaxOrders}이어야 합니다.");
        }

        if (orderSettings.Validate() is { Count: > 0 } errors)
        {
            throw new BusinessRuleException(string.Join(" ", errors));
        }

        if (variants.Count is < MinVariants or > MaxVariants)
        {
            throw new BusinessRuleException($"비교할 정책을 {MinVariants}~{MaxVariants}개 고르세요.");
        }
    }

    private async Task<ComparisonResult> RunVariantAsync(
        InMemoryDatabase initial, PolicyVariant variant, IReadOnlyList<PlannedOrder> plan, Action<int> reportFinished, CancellationToken ct)
    {
        using var database = new InMemoryDatabase();
        await using (var source = await initial.ContextFactory.CreateDbContextAsync(ct))
        await using (var target = await database.ContextFactory.CreateDbContextAsync(ct))
        {
            await WarehouseSnapshot.CopyStockAsync(source, target, ct);
            // 가중치와 대기 위치 등 비교하지 않는 항목은 현재 설정을 그대로 쓴다.
            var policy = await target.LoadSettingsAsync<PolicySettings>(SettingRows.PolicySection, ct);
            (policy.Putaway, policy.Retrieval, policy.DualCommand, policy.Relocation) =
                (variant.Putaway, variant.Retrieval, variant.DualCommand, variant.Relocation);
            await target.UpsertSettingsAsync(SettingRows.From(policy), ct);
            await target.SaveChangesAsync(ct);
        }

        await using var services = BuildServices(database);
        await services.GetRequiredService<SimulationInitializer>().InitializeAsync(ct);
        // 실제 시간에 맞춰 시계를 돌리는 서비스만 빼고 모두 시작한다.
        var hosted = services.GetServices<IHostedService>().Where(s => s is not BackgroundService).ToList();
        try
        {
            foreach (var service in hosted)
            {
                await service.StartAsync(ct);
            }

            return await ProcessAsync(services, database, variant, plan, reportFinished, ct);
        }
        finally
        {
            foreach (var service in hosted.AsEnumerable().Reverse())
            {
                await service.StopAsync(CancellationToken.None);
            }
        }
    }

    private static async Task<ComparisonResult> ProcessAsync(
        ServiceProvider services, InMemoryDatabase database, PolicyVariant variant, IReadOnlyList<PlannedOrder> plan,
        Action<int> reportFinished, CancellationToken ct)
    {
        var clock = services.GetRequiredService<SimulationClock>();
        var orders = services.GetRequiredService<OrderService>();
        var start = clock.UtcNow;
        var (registered, unallocated) = (0, 0);
        Exception? failure = null;
        foreach (var order in plan)
        {
            clock.Schedule(start + order.After, async () =>
            {
                try
                {
                    var lot = variant.Retrieval == RetrievalPolicyType.LotSpecified ? order.LotNo : null;
                    var result = await orders.RegisterAsync(order.Type, Priority, [new OrderLineInput(order.ItemCode, lot, 1)], ct, "정책 비교");
                    if (result.AllocatedQty == 0)
                    {
                        await orders.CancelOrderAsync(result.OrderNo, ct);
                        unallocated++;
                    }
                }
                catch (Exception ex)
                {
                    // 시계는 예약된 일의 예외를 기록만 하므로, 비교를 중단하도록 밖으로 전달한다.
                    failure ??= ex;
                }

                registered++;
            });
        }

        var (finished, lastProgress) = (0, start);
        while (finished < plan.Count)
        {
            ct.ThrowIfCancellationRequested();
            await clock.AdvanceToAsync(clock.UtcNow + Step);
            if (failure is not null)
            {
                throw new InvalidOperationException($"{variant.Name} 정책의 오더를 등록하지 못했습니다: {failure.Message}", failure);
            }

            await using var db = await database.ContextFactory.CreateDbContextAsync(ct);
            var completed = await db.WorkTasks.CountAsync(t => t.Status == WorkTaskStatus.Completed && t.TaskType != WorkTaskType.Relocation, ct);
            if (completed + unallocated > finished || registered < plan.Count)
            {
                lastProgress = clock.UtcNow;
            }
            else if (clock.UtcNow - lastProgress > MaxIdleTime)
            {
                throw new InvalidOperationException($"{variant.Name} 정책의 작업이 {MaxIdleTime.TotalHours:N0}시간(시뮬레이션) 동안 진행되지 않았습니다.");
            }

            if (completed + unallocated != finished)
            {
                finished = completed + unallocated;
                reportFinished(finished);
            }
        }

        var operations = services.GetRequiredService<ICraneOperations>();
        var utilization = services.GetRequiredService<IReadOnlyList<ICraneDriver>>().Average(c => operations.GetActivity(c.CraneNo).Utilization);
        // 마지막 완료 보고까지 재고에 반영한 뒤 집계한다.
        foreach (var pump in services.GetServices<IInterfacePump>())
        {
            await pump.ProcessPendingAsync(ct);
        }

        await using var result = await database.ContextFactory.CreateDbContextAsync(ct);
        var end = await result.WorkTasks.Where(t => t.TaskType != WorkTaskType.Relocation).MaxAsync(t => t.CompletedAt, ct) ?? start;
        return new ComparisonResult(
            variant,
            await KpiCalculator.CalculateAsync(result, start, end, ct),
            utilization,
            unallocated,
            end - start,
            await services.GetRequiredService<IntegrityService>().CheckAsync(ct));
    }

    private ServiceProvider BuildServices(InMemoryDatabase database) =>
        new ServiceCollection()
            // 고속 실행의 정상 로그 수천 줄이 운영 로그를 덮지 않도록 경고부터 남긴다.
            .AddLogging(b => b.SetMinimumLevel(LogLevel.Warning).AddSerilog(Log.Logger.ForContext("Run", "정책 비교"), dispose: false))
            .AddSingleton(layout)
            .AddSingleton(craneSpec)
            .AddSingleton(demoData)
            .AddSingleton(database.ContextFactory)
            .AddInterfaceServices()
            .AddAsrsSimulator()
            .AddAsrsWcs()
            .AddAsrsWms()
            .AddSingleton<SimulationInitializer>()
            .AddSingleton<TimeProvider>(new StoppedTimeProvider())
            .BuildServiceProvider();

    /// <summary>PC 속도에 따라 시뮬레이션 시각이 달라지지 않도록, 비교하는 동안에는 실제 시간이 흐르지 않는 것으로 한다.</summary>
    private sealed class StoppedTimeProvider : TimeProvider
    {
        public override long GetTimestamp() => 0;
    }
}
