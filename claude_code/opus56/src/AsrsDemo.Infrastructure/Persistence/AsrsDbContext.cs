using AsrsDemo.Domain.Alarms;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Items;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Settings;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;
using Microsoft.EntityFrameworkCore;

namespace AsrsDemo.Infrastructure.Persistence;

public sealed class AsrsDbContext(DbContextOptions<AsrsDbContext> options) : DbContext(options)
{
    private const int CodeLength = 40;

    public DbSet<Item> Items => Set<Item>();
    public DbSet<Location> Locations => Set<Location>();
    public DbSet<Pallet> Pallets => Set<Pallet>();
    public DbSet<WorkOrder> WorkOrders => Set<WorkOrder>();
    public DbSet<WorkOrderLine> WorkOrderLines => Set<WorkOrderLine>();
    public DbSet<WorkTask> WorkTasks => Set<WorkTask>();
    public DbSet<Crane> Cranes => Set<Crane>();
    public DbSet<CraneEventLog> CraneEventLogs => Set<CraneEventLog>();
    public DbSet<Alarm> Alarms => Set<Alarm>();
    public DbSet<StockTransaction> StockTransactions => Set<StockTransaction>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();

    public DbSet<WmsToWcsMessage> WmsToWcsMessages => Set<WmsToWcsMessage>();
    public DbSet<WcsToWmsMessage> WcsToWmsMessages => Set<WcsToWmsMessage>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        IncrementVersions();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        IncrementVersions();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        // DB를 직접 열어 봐도 알아볼 수 있도록 열거형은 이름으로 저장한다.
        configurationBuilder.Properties<Enum>().HaveConversion<string>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Item>(e =>
        {
            e.ToTable("Item");
            e.HasKey(x => x.ItemCode);
            e.Property(x => x.ItemCode).HasMaxLength(CodeLength);
            e.Ignore(x => x.PalletWeight);
        });

        modelBuilder.Entity<Location>(e =>
        {
            e.ToTable("Location");
            e.HasKey(x => x.LocationCode);
            e.Property(x => x.LocationCode).HasMaxLength(CodeLength);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasIndex(x => new { x.Aisle, x.Side, x.Bay, x.Level, x.Depth }).IsUnique();
        });

        modelBuilder.Entity<Pallet>(e =>
        {
            e.ToTable("Pallet");
            e.HasKey(x => x.Lpn);
            e.Property(x => x.Lpn).HasMaxLength(CodeLength);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemCode).OnDelete(DeleteBehavior.Restrict);
            // 1셀 = 1파렛트. 랙에 없는 파렛트는 null이라 유일 제약에 걸리지 않는다.
            e.HasOne<Location>().WithOne().HasForeignKey<Pallet>(x => x.LocationCode).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.LotNo);
        });

        modelBuilder.Entity<WorkOrder>(e =>
        {
            e.ToTable("WorkOrder");
            e.HasKey(x => x.OrderNo);
            e.Property(x => x.OrderNo).HasMaxLength(CodeLength);
            e.Ignore(x => x.ShortageQty);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.OrderNo).OnDelete(DeleteBehavior.Cascade);
            // 상태 전이는 전체 행의 수량을 보고 판단하므로 행을 항상 함께 읽는다.
            e.Navigation(x => x.Lines).AutoInclude();
            e.HasIndex(x => x.CreatedAt);
        });

        modelBuilder.Entity<WorkOrderLine>(e =>
        {
            e.ToTable("WorkOrderLine");
            e.HasKey(x => new { x.OrderNo, x.LineNo });
            e.Property(x => x.LineNo).ValueGeneratedNever();
            e.Ignore(x => x.ShortageQty);
            e.Ignore(x => x.OutstandingQty);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemCode).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<WorkTask>(e =>
        {
            e.ToTable("WorkTask");
            e.HasKey(x => x.TaskNo);
            e.Property(x => x.TaskNo).HasMaxLength(CodeLength);
            e.HasOne<WorkOrderLine>().WithMany().HasForeignKey(x => new { x.OrderNo, x.OrderLineNo }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Pallet>().WithMany().HasForeignKey(x => x.Lpn).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Crane>().WithMany().HasForeignKey(x => x.CraneNo).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.PairTaskNo).HasMaxLength(CodeLength);
            e.HasIndex(x => new { x.CraneNo, x.Status });
        });

        modelBuilder.Entity<Crane>(e =>
        {
            e.ToTable("Crane");
            e.HasKey(x => x.CraneNo);
            e.Property(x => x.CraneNo).ValueGeneratedNever();
        });

        modelBuilder.Entity<CraneEventLog>(e =>
        {
            e.ToTable("CraneEventLog");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.OccurredAt);
        });

        modelBuilder.Entity<Alarm>(e =>
        {
            e.ToTable("Alarm");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.OccurredAt);
        });

        modelBuilder.Entity<StockTransaction>(e =>
        {
            e.ToTable("StockTransaction");
            e.HasKey(x => x.TxNo);
            e.HasIndex(x => x.CreatedAt);
            e.HasIndex(x => x.ItemCode);
        });

        modelBuilder.Entity<SystemSetting>(e =>
        {
            e.ToTable("SystemSetting");
            e.HasKey(x => x.Key);
        });

        ConfigureInterfaceTable<WmsToWcsMessage>(modelBuilder, "IF_WMS_TO_WCS");
        ConfigureInterfaceTable<WcsToWmsMessage>(modelBuilder, "IF_WCS_TO_WMS");
    }

    private static void ConfigureInterfaceTable<TMessage>(ModelBuilder modelBuilder, string tableName)
        where TMessage : InterfaceMessage =>
        modelBuilder.Entity<TMessage>(e =>
        {
            e.ToTable(tableName);
            e.HasKey(x => x.Seq);
            // 같은 메시지가 두 번 들어오지 못하게 막는다.
            e.HasIndex(x => x.MessageId).IsUnique();
            e.HasIndex(x => x.Status);
        });

    private void IncrementVersions()
    {
        foreach (var entry in ChangeTracker.Entries<IVersioned>().Where(e => e.State == EntityState.Modified))
        {
            var version = entry.Property<int>(nameof(IVersioned.Version));
            version.CurrentValue = version.OriginalValue + 1;
        }
    }
}
