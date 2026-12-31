using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Infrastructure.Seeding;
using AsrsDemo.Wcs.Alarms;
using AsrsDemo.Wcs.Operations;
using AsrsDemo.Wms.Demo;
using AsrsDemo.Wms.Orders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AsrsDemo.App.Services;

/// <param name="WhatToSee">시연할 때 볼 화면과 볼 점.</param>
public sealed record Scenario(string Code, string Name, string Description, string WhatToSee);

public sealed record ScenarioLogEntry(DateTime OccurredAtUtc, string Text);

/// <param name="OrderNos">시나리오가 등록한 오더.</param>
/// <param name="IsRunning">아직 할 단계가 남아 있으면 true. 등록한 오더의 완료 여부와는 별개다.</param>
public sealed record ScenarioRun(Scenario Scenario, bool IsRunning, IReadOnlyList<string> OrderNos, IReadOnlyList<ScenarioLogEntry> Log);

/// <summary>12장의 데모 시나리오. 실제 오더 등록과 이상 주입만으로 상황을 만들고, 처리는 WMS와 WCS가 평소대로 한다.</summary>
public sealed class ScenarioRunner(
    OrderService orders,
    DemoOrderSource source,
    IFaultInjector faults,
    ICraneOperations operations,
    AlarmService alarms,
    IReadOnlyList<ICraneDriver> cranes,
    ISimulationClock clock,
    ISimulationControl control,
    IOptions<DemoDataOptions> demoData,
    ILogger<ScenarioRunner> logger)
{
    private const int FaultyCraneNo = 2;
    private const int NormalPriority = 5;
    private const int LowPriority = 3;
    private const int PeakOrders = 60;
    private const int MaxOrdersToReachCrane = 30;

    private static readonly TimeSpan UrgentDelay = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan FaultTimeout = TimeSpan.FromMinutes(10);

    private readonly Lock _lock = new();
    private ScenarioRun? _current;

    public static IReadOnlyList<Scenario> Scenarios { get; } =
    [
        new("S1", "기본 입출고", "입고 3건과 출고 3건을 등록합니다.", "크레인 모니터링에서 등록부터 재고 반영까지의 전체 흐름을 봅니다."),
        new("S2", "피크 타임", "입고 30건과 출고 30건을 한꺼번에 등록합니다.", "작업이 동마다 나뉘고, 입고와 출고가 복합 동작으로 묶입니다."),
        new("S3", "이중입고", "입고 중에 E101이 나게 합니다.", "알람이 난 뒤 같은 동의 다른 셀로 자동 재할당되어 입고가 끝납니다."),
        new("S4", "크레인 고장", "2호기를 포크 이상으로 멈추고, 멈춘 뒤 오더를 더 등록합니다.",
            "대기 작업과 새 오더가 남은 동으로 갑니다. 2호기는 알람 화면에서 [확인] → [리셋] 후 멈춘 작업을 처리하면 복구됩니다."),
        new("S5", "긴급 출고", "출고 12건이 밀려 있을 때 우선순위 9 출고를 넣습니다.", "작업 큐에서 긴급 작업이 먼저 온 작업들을 앞지릅니다."),
    ];

    /// <summary>마지막으로 실행한 시나리오. 없으면 null.</summary>
    public ScenarioRun? Current
    {
        get
        {
            lock (_lock)
            {
                return _current;
            }
        }
    }

    /// <summary>첫 단계를 실행한다. 나중 단계는 시뮬레이션 시간에 맞춰 이어진다.</summary>
    public async Task StartAsync(Scenario scenario, CancellationToken ct = default)
    {
        await EnsureReadyAsync(scenario, ct);
        lock (_lock)
        {
            if (_current is { IsRunning: true } running)
            {
                throw new BusinessRuleException($"{running.Scenario.Name} 시나리오가 아직 진행 중입니다.");
            }

            _current = new ScenarioRun(scenario, true, [], []);
        }

        logger.LogInformation("시나리오 시작: {Code} {Name}", scenario.Code, scenario.Name);
        try
        {
            var random = new Random(demoData.Value.RandomSeed);
            var continues = scenario.Code switch
            {
                "S1" => await RunBasicAsync(random, ct),
                "S2" => await RunPeakAsync(random, ct),
                "S3" => await RunDoubleStorageAsync(random, ct),
                "S4" => await RunCraneFaultAsync(random, ct),
                "S5" => await RunUrgentAsync(random, ct),
                _ => throw new ArgumentException($"없는 시나리오입니다: {scenario.Code}", nameof(scenario)),
            };
            if (!continues)
            {
                Finish();
            }
        }
        catch
        {
            Finish();
            throw;
        }
    }

    private async Task EnsureReadyAsync(Scenario scenario, CancellationToken ct)
    {
        if (control.IsPaused)
        {
            throw new BusinessRuleException("일시정지 중입니다. 먼저 재개하세요.");
        }

        if (operations.IsEmergencyStopped)
        {
            throw new BusinessRuleException("비상정지 중입니다. 먼저 해제하고 알람 화면에서 크레인을 리셋하세요.");
        }

        // 멈춘 작업이 남은 크레인은 작업자가 처리할 때까지 새 작업을 받지 않는다.
        var blocked = (await alarms.GetStoppedTasksAsync(ct)).Select(t => t.CraneNo).ToHashSet();
        bool IsAvailable(int craneNo) => !blocked.Contains(craneNo) && !operations.GetActivity(craneNo).IsOffline
            && GetStatus(craneNo) is { Mode: CraneMode.Auto, State: not (CraneState.Fault or CraneState.EStop) };
        if (!cranes.Any(c => IsAvailable(c.CraneNo)))
        {
            throw new BusinessRuleException("자동으로 가동 중인 크레인이 없습니다. 알람 화면에서 멈춘 작업과 크레인을 먼저 처리하세요.");
        }

        if (scenario.Code == "S4")
        {
            if (cranes.Count < FaultyCraneNo)
            {
                throw new BusinessRuleException("이 시나리오는 동이 2개 이상이어야 실행할 수 있습니다.");
            }

            if (!IsAvailable(FaultyCraneNo))
            {
                throw new BusinessRuleException($"{FaultyCraneNo}호기가 자동으로 가동 중이고 멈춘 작업이 없어야 실행할 수 있습니다.");
            }
        }
    }

    private async Task<bool> RunBasicAsync(Random random, CancellationToken ct)
    {
        await RegisterManyAsync(3, 3, NormalPriority, random, ct);
        return false;
    }

    private async Task<bool> RunPeakAsync(Random random, CancellationToken ct)
    {
        await RegisterManyAsync(PeakOrders / 2, PeakOrders / 2, NormalPriority, random, ct);
        return false;
    }

    private async Task<bool> RunDoubleStorageAsync(Random random, CancellationToken ct)
    {
        var tasks = await RegisterManyAsync(3, 0, NormalPriority, random, ct);
        if (tasks.Count == 0)
        {
            throw new BusinessRuleException("입고할 빈 셀이 없어 시나리오를 실행할 수 없습니다.");
        }

        var craneNo = tasks[0].CraneNo;
        faults.Inject(craneNo, CraneAlarmCodes.DoubleStorage);
        Log($"{craneNo}호기가 다음에 셀에 내릴 때 이중입고(E101)가 나게 했습니다.");
        return false;
    }

    private async Task<bool> RunCraneFaultAsync(Random random, CancellationToken ct)
    {
        // 고장 전에 2호기에도 실행할 작업과 대기 작업이 있어야 재할당을 보여줄 수 있다.
        var assigned = 0;
        for (var i = 0; i < MaxOrdersToReachCrane && assigned < 3; i++)
        {
            var type = i % 2 == 0 ? OrderType.Inbound : OrderType.Outbound;
            assigned += (await RegisterAsync(type, NormalPriority, random, ct)).Count(t => t.CraneNo == FaultyCraneNo);
        }

        if (assigned == 0)
        {
            throw new BusinessRuleException($"{FaultyCraneNo}호기에 할당할 작업이 없어 시나리오를 실행할 수 없습니다.");
        }

        Log($"오더를 등록했습니다. {FaultyCraneNo}호기 작업 {assigned}건.");
        faults.Inject(FaultyCraneNo, CraneAlarmCodes.ForkTimeout);
        Log($"{FaultyCraneNo}호기가 다음에 포크를 움직일 때 포크 이상(E201)이 나게 했습니다.");
        WaitForFault(random, clock.UtcNow);
        return true;
    }

    private void WaitForFault(Random random, DateTime injectedAt) => Schedule(PollInterval, async () =>
    {
        // 크레인이 멈춘 순간에는 WMS가 아직 모를 수 있다. 알람이 저장된 뒤에 등록해야 새 오더가 다른 동으로 간다.
        var isReported = (await alarms.GetAlarmsAsync(openOnly: true))
            .Any(a => a.Code == CraneAlarmCodes.ForkTimeout && a.CraneNo == FaultyCraneNo && a.OccurredAt >= injectedAt);
        if (!isReported)
        {
            if (clock.UtcNow - injectedAt >= FaultTimeout)
            {
                Log($"{FaultyCraneNo}호기에 이상이 나지 않아 시나리오를 마칩니다.");
                Finish();
                return;
            }

            WaitForFault(random, injectedAt);
            return;
        }

        Log($"{FaultyCraneNo}호기가 멈췄습니다. 오더를 더 등록합니다.");
        await RegisterManyAsync(3, 3, NormalPriority, random, CancellationToken.None);
        Finish();
    });

    private async Task<bool> RunUrgentAsync(Random random, CancellationToken ct)
    {
        await RegisterManyAsync(0, 12, LowPriority, random, ct);
        Schedule(UrgentDelay, async () =>
        {
            var tasks = await RegisterAsync(OrderType.Outbound, WorkOrder.MaxPriority, random, CancellationToken.None);
            Log(tasks.Count == 0
                ? "긴급 출고에 할당할 재고가 없습니다."
                : $"긴급 출고 {tasks[0].TaskNo}을(를) {tasks[0].CraneNo}호기에 넣었습니다. 실행 중인 작업 다음에 바로 시작합니다.");
            Finish();
        });
        return true;
    }

    /// <summary>파렛트 1개짜리 오더를 입고와 출고를 번갈아 등록한다.</summary>
    private async Task<List<OrderTaskRow>> RegisterManyAsync(int inbound, int outbound, int priority, Random random, CancellationToken ct)
    {
        var tasks = new List<OrderTaskRow>();
        for (var i = 0; i < Math.Max(inbound, outbound); i++)
        {
            if (i < inbound)
            {
                tasks.AddRange(await RegisterAsync(OrderType.Inbound, priority, random, ct));
            }

            if (i < outbound)
            {
                tasks.AddRange(await RegisterAsync(OrderType.Outbound, priority, random, ct));
            }
        }

        Log($"입고 {inbound}건, 출고 {outbound}건 중 {tasks.Count}건을 할당했습니다. {DescribeAisles(tasks)}");
        return tasks;
    }

    /// <returns>할당된 작업. 재고나 빈 셀이 없으면 비어 있다.</returns>
    private async Task<IReadOnlyList<OrderTaskRow>> RegisterAsync(OrderType type, int priority, Random random, CancellationToken ct)
    {
        var current = Current!;
        if (await source.PickAsync(type, AbcRatio.Default, random, ct) is not { } line)
        {
            return [];
        }

        var result = await orders.RegisterAsync(type, priority, [line], ct, $"시나리오 {current.Scenario.Code}");
        if (result.AllocatedQty == 0)
        {
            // 재고나 빈 셀이 없어 할당하지 못한 오더를 남기지 않는다.
            await orders.CancelOrderAsync(result.OrderNo, ct);
            return [];
        }

        lock (_lock)
        {
            _current = _current! with { OrderNos = [.. _current.OrderNos, result.OrderNo] };
        }

        return (await orders.GetDetailAsync(result.OrderNo, ct)).Tasks;
    }

    private void Schedule(TimeSpan delay, Func<Task> step) => clock.Schedule(clock.UtcNow + delay, async () =>
    {
        try
        {
            await step();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "시나리오 단계를 실행하지 못했습니다");
            Log($"실행하지 못했습니다: {ex.Message}");
            Finish();
        }
    });

    private CraneStatus GetStatus(int craneNo) => cranes.Single(c => c.CraneNo == craneNo).GetStatus();

    private static string DescribeAisles(IEnumerable<OrderTaskRow> tasks) =>
        string.Join(", ", tasks.CountBy(t => t.CraneNo).OrderBy(p => p.Key).Select(p => $"{p.Key}동 {p.Value}건"));

    private void Log(string text)
    {
        lock (_lock)
        {
            _current = _current! with { Log = [.. _current.Log, new ScenarioLogEntry(clock.UtcNow, text)] };
        }

        logger.LogInformation("시나리오: {Text}", text);
    }

    private void Finish()
    {
        lock (_lock)
        {
            _current = _current! with { IsRunning = false };
        }
    }
}
