using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Infrastructure.Persistence;
using AsrsDemo.Simulator;
using Microsoft.EntityFrameworkCore;

namespace AsrsDemo.App.Services;

/// <summary>프로그램을 시작할 때 저장된 시각과 재고로 시뮬레이터의 초기 상태를 맞춘다.</summary>
public sealed class SimulationInitializer(
    IDbContextFactory<AsrsDbContext> contextFactory,
    SimulationClock clock,
    VirtualWarehouse warehouse,
    IReadOnlyList<ICraneDriver> cranes,
    IEnumerable<IInterfacePump> pumps)
{
    public async Task InitializeAsync(CancellationToken ct)
    {
        await using (var db = await contextFactory.CreateDbContextAsync(ct))
        {
            clock.Reset(await db.GetSimulationTimeAsync(ct));
        }

        // 종료 직전의 보고가 장부에 반영되지 않은 채 남아 있으면 실물 위치를 잘못 복원하므로 먼저 처리한다.
        foreach (var pump in pumps)
        {
            await pump.ProcessPendingAsync(ct);
        }

        await RestoreAsync(ct);
    }

    private async Task RestoreAsync(CancellationToken ct)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var stored = await (
            from pallet in db.Pallets.AsNoTracking()
            where pallet.PositionType == PalletPositionType.Rack
            join location in db.Locations on pallet.LocationCode equals location.LocationCode
            select new { pallet.Lpn, pallet.Weight, location.Aisle, location.Side, location.Bay, location.Level }).ToListAsync(ct);
        foreach (var x in stored)
        {
            warehouse.PutCell(new CellAddress(x.Aisle, x.Side, x.Bay, x.Level), new Cargo(x.Lpn, x.Weight));
        }

        var waitingToShip = await (
            from pallet in db.Pallets.AsNoTracking()
            where pallet.PositionType == PalletPositionType.OutboundStation
            join task in db.WorkTasks on pallet.Lpn equals task.Lpn
            where task.TaskType == WorkTaskType.Outbound && task.Status == WorkTaskStatus.Completed
            orderby task.CompletedAt, task.TaskNo
            select new { task.CraneNo, pallet.Lpn, pallet.Weight }).ToListAsync(ct);
        foreach (var x in waitingToShip)
        {
            if (!warehouse.TryPutOutbound(x.CraneNo, new Cargo(x.Lpn, x.Weight)))
            {
                throw new InvalidOperationException($"{x.CraneNo}동 출고대에 파렛트 {x.Lpn}을(를) 복원할 자리가 없습니다.");
            }
        }

        var savedCranes = await db.Cranes.AsNoTracking().ToDictionaryAsync(c => c.CraneNo, ct);
        foreach (var crane in cranes.OfType<VirtualCrane>())
        {
            var saved = savedCranes[crane.CraneNo];
            var cargo = saved.LoadedLpn is { } lpn
                ? await db.Pallets.Where(p => p.Lpn == lpn).Select(p => new Cargo(p.Lpn, p.Weight)).SingleAsync(ct)
                : null;
            // 오프라인은 통신이 끊겼다는 뜻이므로 새로 연결된 지금은 자동 모드로 시작한다.
            crane.Restore(
                saved.Mode == CraneMode.Offline ? CraneMode.Auto : saved.Mode,
                new CranePosition(saved.CurrentBay, saved.CurrentLevel),
                cargo,
                saved.State is CraneState.Fault or CraneState.EStop ? saved.State : CraneState.Idle);
        }
    }
}
