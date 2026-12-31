using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Items;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Domain.Alarms;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AsrsDemo.Tests;

public sealed class PersistenceTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 1, 1, 3, 4, 5, DateTimeKind.Utc);
    private readonly TestDatabase _database = new();

    public PersistenceTests() => AsrsDatabase.Migrate(_database.Paths);

    public void Dispose() => _database.Dispose();

    [Fact]
    public void Migrations_match_the_model_and_wal_is_on()
    {
        using var db = _database.Open();

        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal("wal", db.Database.SqlQueryRaw<string>("SELECT journal_mode AS Value FROM pragma_journal_mode").Single());
    }

    [Fact]
    public void Every_entity_survives_a_round_trip()
    {
        using (var db = _database.Open())
        {
            AddCell(db, bay: 1);
            db.Add(StoredPallet("P1", bay: 1));
            db.Add(new Crane(1));
            var order = new WorkOrder("O1", OrderType.Outbound, 9, "tester", Now);
            order.AddLine("ITEM", "LOT", 2);
            order.Allocate(new Dictionary<int, int> { [1] = 1 });
            db.Add(order);
            db.Add(new WorkTask("T1", WorkTaskType.Outbound, "O1", 1, "P1", "01-L-01-01-1", "OUT", 1, 9, Now));
            var alarm = new Alarm("E102", 1, "T1", AlarmSeverity.Error, Now);
            alarm.Acknowledge(Now.AddMinutes(1));
            db.Add(alarm);
            db.Add(new CraneEventLog(1, CraneState.Loading, 1.5, 2, "T1", Now));
            db.Add(new StockTransaction(StockTransactionType.Initial, "P1", "ITEM", 10, null, "01-L-01-01-1", null, Now));
            db.SaveChanges();
        }

        using var read = _database.Open();
        var pallet = read.Pallets.Single();
        Assert.Equal((PalletPositionType.Rack, "01-L-01-01-1", Now), (pallet.PositionType, pallet.LocationCode, pallet.InboundAt!.Value));
        Assert.Equal(DateTimeKind.Utc, pallet.InboundAt!.Value.Kind);
        var savedOrder = read.WorkOrders.Single();
        Assert.Equal((OrderStatus.PartiallyAllocated, 1), (savedOrder.Status, savedOrder.ShortageQty));
        Assert.Equal((WorkTaskStatus.Created, "O1"), (read.WorkTasks.Single().Status, read.WorkTasks.Single().OrderNo));
        Assert.Equal((AlarmStatus.Acknowledged, Now.AddMinutes(1)), (read.Alarms.Single().Status, read.Alarms.Single().AckAt!.Value));
        Assert.Equal((CraneState.Loading, 1.5), (read.CraneEventLogs.Single().State, read.CraneEventLogs.Single().Bay));
        Assert.Equal(1, read.StockTransactions.Single().TxNo);
        Assert.Equal(CraneState.Idle, read.Cranes.Single().State);
        Assert.Equal("Occupied", read.Database.SqlQueryRaw<string>("SELECT Status AS Value FROM Location").Single());
    }

    [Fact]
    public void Non_utc_time_is_rejected()
    {
        using var db = _database.Open();
        db.Add(new Alarm("E101", null, null, AlarmSeverity.Error, DateTime.SpecifyKind(Now, DateTimeKind.Local)));

        var error = Assert.ThrowsAny<Exception>(() => db.SaveChanges());
        Assert.Contains("UTC", error.GetBaseException().Message);
    }

    [Fact]
    public void Second_writer_of_the_same_cell_gets_a_concurrency_error()
    {
        using (var setup = _database.Open())
        {
            setup.Add(new Location(1, RackSide.Left, 1, 1, 1, 1000, HeightClass.Low, AbcClass.A));
            setup.SaveChanges();
        }

        using var first = _database.Open();
        using var second = _database.Open();
        first.Locations.Single().ReserveInbound();
        second.Locations.Single().ReserveInbound();
        first.SaveChanges();

        Assert.Throws<DbUpdateConcurrencyException>(() => second.SaveChanges());
        Assert.Equal(1, first.Locations.Single().Version);
    }

    [Fact]
    public void Two_pallets_cannot_share_one_cell()
    {
        using var db = _database.Open();
        AddCell(db, bay: 1);
        db.Add(StoredPallet("P1", bay: 1));
        db.SaveChanges();
        db.ChangeTracker.Clear();

        db.Add(StoredPallet("P2", bay: 1));

        Assert.Throws<DbUpdateException>(() => db.SaveChanges());
    }

    private static void AddCell(AsrsDbContext db, int bay)
    {
        db.Add(new Item("ITEM", "시험 품목", AbcClass.A, 1, 10, HeightClass.Low, null, 0));
        var cell = new Location(1, RackSide.Left, bay, 1, 1, 1000, HeightClass.Low, AbcClass.A);
        cell.ReserveInbound();
        cell.CompleteInbound();
        db.Add(cell);
    }

    private static Pallet StoredPallet(string lpn, int bay)
    {
        var pallet = new Pallet(lpn, "ITEM", "LOT", 10, 10, null);
        pallet.ArriveAtInboundStation();
        pallet.MoveOntoCrane();
        pallet.StoreInRack(Location.FormatCode(1, RackSide.Left, bay, 1, 1), Now);
        return pallet;
    }
}
