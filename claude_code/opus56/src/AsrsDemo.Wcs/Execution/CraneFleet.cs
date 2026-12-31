using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Contracts.Stations;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Wcs.Dispatching;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AsrsDemo.Wcs.Execution;

/// <summary>모든 크레인의 실행 관리자. 자동 실행(<see cref="WcsEngine"/>)과 수동 조작이 함께 쓴다.</summary>
internal sealed class CraneFleet(
    IReadOnlyList<ICraneDriver> drivers,
    IStationDriver stations,
    IFieldHandling field,
    IDbContextFactory<AsrsDbContext> contextFactory,
    IDispatchPolicy dispatchPolicy,
    IOptions<WarehouseLayout> layout,
    IOptions<CraneSpec> craneSpec,
    ISimulationClock clock,
    ILogger<CraneController> logger)
{
    public IReadOnlyList<CraneController> Controllers { get; } =
        [.. drivers.Select(d => new CraneController(d, stations, field, contextFactory,
            new CycleDispatcher(dispatchPolicy, new TravelTimeCalculator(craneSpec.Value, layout.Value)), layout.Value, clock, logger))];

    private volatile bool _isEmergencyStopped;

    public bool IsEmergencyStopped => _isEmergencyStopped;

    /// <returns>이미 비상정지 중이었으면 false.</returns>
    public async Task<bool> StopAllAsync()
    {
        if (Interlocked.Exchange(ref _isEmergencyStopped, true))
        {
            return false;
        }

        foreach (var driver in drivers)
        {
            await driver.StopAsync(CancellationToken.None);
        }

        return true;
    }

    /// <returns>비상정지 중이 아니었으면 false.</returns>
    public bool ReleaseEmergencyStop() => Interlocked.Exchange(ref _isEmergencyStopped, false);

    /// <summary>비상정지로 멈춘 채 종료했으면 다시 시작해도 비상정지 상태로 둔다.</summary>
    public void RestoreEmergencyStop() =>
        _isEmergencyStopped = drivers.Any(d => d.GetStatus().State == CraneState.EStop);

    public CraneController Get(int craneNo) => Controllers.Single(c => c.CraneNo == craneNo);
}
