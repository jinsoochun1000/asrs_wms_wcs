using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Infrastructure.Seeding;
using AsrsDemo.Wms.Orders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AsrsDemo.Wms.Demo;

/// <param name="OrdersPerHour">시뮬레이션 시간 1시간에 등록할 평균 오더 수. 오더 하나는 파렛트 1개다.</param>
/// <param name="InboundRatio">입고 비율(0~1). 나머지는 출고다.</param>
public sealed record AutoOrderSettings(int OrdersPerHour, double InboundRatio, AbcRatio Abc)
{
    public const int MaxOrdersPerHour = 1000;

    public static AutoOrderSettings Default { get; } = new(120, 0.5, AbcRatio.Default);

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (OrdersPerHour is < 1 or > MaxOrdersPerHour)
        {
            errors.Add($"시간당 건수는 1~{MaxOrdersPerHour:N0}이어야 합니다.");
        }

        if (InboundRatio is not (>= 0 and <= 1))
        {
            errors.Add("입고 비율은 0~100%여야 합니다.");
        }

        double[] ratios = [Abc.A, Abc.B, Abc.C];
        if (ratios.Any(r => !double.IsFinite(r) || r < 0) || ratios.Sum() <= 0)
        {
            errors.Add("ABC 비율은 0 이상이고 하나는 0보다 커야 합니다.");
        }

        return errors;
    }
}

/// <param name="Skipped">재고나 빈 셀이 없어 등록하지 않았거나 취소한 건수.</param>
public sealed record AutoOrderStatus(bool IsRunning, int Registered, int Skipped, string? LastOrderNo);

/// <summary>
/// 시뮬레이션 시간에 맞춰 오더를 계속 등록한다. 실제 주문처럼 간격은 평균을 중심으로 불규칙하지만,
/// 난수 시드가 고정이라 같은 상태에서 시작하면 같은 순서로 만든다.
/// </summary>
public sealed class AutoOrderGenerator(
    DemoOrderSource source, OrderService orders, ISimulationClock clock, IOptions<DemoDataOptions> demoData, ILogger<AutoOrderGenerator> logger)
{
    private const string Requester = "자동 생성";
    private const int Priority = 5;

    private readonly Lock _lock = new();
    private IDisposable? _next;
    private Random _random = new(0);
    private AutoOrderStatus _status = new(false, 0, 0, null);

    public AutoOrderStatus Status
    {
        get
        {
            lock (_lock)
            {
                return _status;
            }
        }
    }

    /// <summary>이미 만드는 중이면 새 조건으로 바꿔 처음부터 센다.</summary>
    public void Start(AutoOrderSettings settings)
    {
        if (settings.Validate() is { Count: > 0 } errors)
        {
            throw new BusinessRuleException(string.Join(" ", errors));
        }

        lock (_lock)
        {
            _next?.Dispose();
            _random = new Random(demoData.Value.RandomSeed);
            _status = new AutoOrderStatus(true, 0, 0, null);
            ScheduleNext(settings, clock.UtcNow);
        }

        logger.LogInformation("자동 오더 시작: {Settings}", settings);
    }

    public void Stop()
    {
        lock (_lock)
        {
            _next?.Dispose();
            _next = null;
            _status = _status with { IsRunning = false };
        }

        logger.LogInformation("자동 오더 중지: 등록 {Registered}건, 건너뜀 {Skipped}건", Status.Registered, Status.Skipped);
    }

    private void ScheduleNext(AutoOrderSettings settings, DateTime from)
    {
        var random = _random;
        var seconds = -Math.Log(1 - random.NextDouble()) * 3600 / settings.OrdersPerHour;
        var due = from.AddSeconds(seconds);
        _next = clock.Schedule(due, async () =>
        {
            lock (_lock)
            {
                // 실행 직전에 중지했거나 새 조건으로 다시 시작했으면 이 예약은 버린다.
                if (!_status.IsRunning || random != _random)
                {
                    return;
                }

                // 이번 등록이 실패해도 다음 오더는 계속되도록 먼저 예약한다.
                ScheduleNext(settings, due);
            }

            var orderNo = await RegisterAsync(settings, random);
            lock (_lock)
            {
                if (random == _random)
                {
                    _status = orderNo is null
                        ? _status with { Skipped = _status.Skipped + 1 }
                        : _status with { Registered = _status.Registered + 1, LastOrderNo = orderNo };
                }
            }
        });
    }

    /// <returns>할당된 오더 번호. 처리할 수 없는 상황이면 null.</returns>
    private async Task<string?> RegisterAsync(AutoOrderSettings settings, Random random)
    {
        var type = random.NextDouble() < settings.InboundRatio ? OrderType.Inbound : OrderType.Outbound;
        if (await source.PickAsync(type, settings.Abc, random) is not { } line)
        {
            return null;
        }

        var result = await orders.RegisterAsync(type, Priority, [line], requestedBy: Requester);
        if (result.AllocatedQty > 0)
        {
            return result.OrderNo;
        }

        // 할당하지 못한 오더가 끝없이 쌓이지 않게 한다.
        await orders.CancelOrderAsync(result.OrderNo);
        return null;
    }
}
