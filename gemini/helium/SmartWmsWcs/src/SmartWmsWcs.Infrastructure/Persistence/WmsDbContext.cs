using Microsoft.EntityFrameworkCore;
using SmartWmsWcs.Domain.Entities;

namespace SmartWmsWcs.Infrastructure.Persistence;

public class WmsDbContext : DbContext
{
    public WmsDbContext(DbContextOptions<WmsDbContext> options) : base(options) { }

    public DbSet<ItemMaster> Items => Set<ItemMaster>();
    public DbSet<Location> Locations => Set<Location>();
    public DbSet<Inventory> Inventories => Set<Inventory>();
    public DbSet<WmsOrder> Orders => Set<WmsOrder>();
    public DbSet<WcsTask> Tasks => Set<WcsTask>();
    public DbSet<CraneStatus> CraneStatuses => Set<CraneStatus>();
    public DbSet<EventLog> EventLogs => Set<EventLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // TB_ITEM_MASTER
        modelBuilder.Entity<ItemMaster>(e =>
        {
            e.ToTable("TB_ITEM_MASTER");
            e.HasKey(x => x.SkuCode);
            e.Property(x => x.SkuCode).HasColumnName("SKU_CODE").HasMaxLength(40);
            e.Property(x => x.ItemName).HasColumnName("ITEM_NAME").HasMaxLength(120).IsRequired();
            e.Property(x => x.Category).HasColumnName("CATEGORY").HasMaxLength(60);
            e.Property(x => x.AbcClass).HasColumnName("ABC_CLASS").HasConversion<string>().HasMaxLength(5);
            e.Property(x => x.SafetyStock).HasColumnName("SAFETY_STOCK");
            e.Property(x => x.MaxLoadWeightKg).HasColumnName("MAX_LOAD_WEIGHT_KG");
            e.Property(x => x.CreatedAt).HasColumnName("CREATED_AT");
        });

        // TB_LOCATION
        modelBuilder.Entity<Location>(e =>
        {
            e.ToTable("TB_LOCATION");
            e.HasKey(x => x.LocationId);
            e.Property(x => x.LocationId).HasColumnName("LOCATION_ID").HasMaxLength(32);
            e.Property(x => x.Aisle).HasColumnName("AISLE");
            e.Property(x => x.Side).HasColumnName("SIDE").HasConversion<string>().HasMaxLength(4);
            e.Property(x => x.Bay).HasColumnName("BAY");
            e.Property(x => x.Level).HasColumnName("LEVEL");
            e.Property(x => x.Depth).HasColumnName("DEPTH");
            e.Property(x => x.Status).HasColumnName("STATUS").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.MaxWeightKg).HasColumnName("MAX_WEIGHT_KG");
            e.Property(x => x.Note).HasColumnName("NOTE").HasMaxLength(200);
            e.Property(x => x.UpdatedAt).HasColumnName("UPDATED_AT");
            e.HasIndex(x => new { x.Aisle, x.Status });
        });

        // TB_INVENTORY
        modelBuilder.Entity<Inventory>(e =>
        {
            e.ToTable("TB_INVENTORY");
            e.HasKey(x => x.InventoryId);
            e.Property(x => x.InventoryId).HasColumnName("INVENTORY_ID").ValueGeneratedOnAdd();
            e.Property(x => x.LocationId).HasColumnName("LOCATION_ID").HasMaxLength(32).IsRequired();
            e.Property(x => x.SkuCode).HasColumnName("SKU_CODE").HasMaxLength(40).IsRequired();
            e.Property(x => x.Quantity).HasColumnName("QUANTITY");
            e.Property(x => x.LotNo).HasColumnName("LOT_NO").HasMaxLength(60).IsRequired();
            e.Property(x => x.ExpiryDate).HasColumnName("EXPIRY_DATE");
            e.Property(x => x.InboundDate).HasColumnName("INBOUND_DATE");
            e.Property(x => x.WeightKg).HasColumnName("WEIGHT_KG");
            e.Property(x => x.UpdatedAt).HasColumnName("UPDATED_AT");

            e.HasIndex(x => x.LocationId);
            e.HasIndex(x => x.SkuCode);
            e.HasIndex(x => x.LotNo);

            e.HasOne(x => x.Item).WithMany().HasForeignKey(x => x.SkuCode).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Location).WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
        });

        // TB_WMS_ORDER
        modelBuilder.Entity<WmsOrder>(e =>
        {
            e.ToTable("TB_WMS_ORDER");
            e.HasKey(x => x.OrderId);
            e.Property(x => x.OrderId).HasColumnName("ORDER_ID").HasMaxLength(40);
            e.Property(x => x.OrderType).HasColumnName("ORDER_TYPE").HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.SkuCode).HasColumnName("SKU_CODE").HasMaxLength(40).IsRequired();
            e.Property(x => x.Quantity).HasColumnName("QUANTITY");
            e.Property(x => x.LotNo).HasColumnName("LOT_NO").HasMaxLength(60);
            e.Property(x => x.ExpiryDate).HasColumnName("EXPIRY_DATE");
            e.Property(x => x.Priority).HasColumnName("PRIORITY");
            e.Property(x => x.Status).HasColumnName("STATUS").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.TargetLocationId).HasColumnName("TARGET_LOCATION_ID").HasMaxLength(32);
            e.Property(x => x.ErrorMessage).HasColumnName("ERROR_MESSAGE").HasMaxLength(300);
            e.Property(x => x.CreatedAt).HasColumnName("CREATED_AT");
            e.Property(x => x.CompletedAt).HasColumnName("COMPLETED_AT");
            e.HasIndex(x => x.Status);
        });

        // TB_WCS_TASK
        modelBuilder.Entity<WcsTask>(e =>
        {
            e.ToTable("TB_WCS_TASK");
            e.HasKey(x => x.TaskId);
            e.Property(x => x.TaskId).HasColumnName("TASK_ID").HasMaxLength(40);
            e.Property(x => x.OrderId).HasColumnName("ORDER_ID").HasMaxLength(40);
            e.Property(x => x.Aisle).HasColumnName("AISLE");
            e.Property(x => x.TaskType).HasColumnName("TASK_TYPE").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasColumnName("STATUS").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.SkuCode).HasColumnName("SKU_CODE").HasMaxLength(40);
            e.Property(x => x.Quantity).HasColumnName("QUANTITY");
            e.Property(x => x.LotNo).HasColumnName("LOT_NO").HasMaxLength(60);
            e.Property(x => x.ExpiryDate).HasColumnName("EXPIRY_DATE");
            e.Property(x => x.SourceLocationId).HasColumnName("SOURCE_LOCATION_ID").HasMaxLength(32);
            e.Property(x => x.SourceBay).HasColumnName("SOURCE_BAY");
            e.Property(x => x.SourceLevel).HasColumnName("SOURCE_LEVEL");
            e.Property(x => x.DestLocationId).HasColumnName("DEST_LOCATION_ID").HasMaxLength(32);
            e.Property(x => x.DestBay).HasColumnName("DEST_BAY");
            e.Property(x => x.DestLevel).HasColumnName("DEST_LEVEL");
            e.Property(x => x.Priority).HasColumnName("PRIORITY");
            e.Property(x => x.IsDualCommandPair).HasColumnName("IS_DUAL_COMMAND_PAIR");
            e.Property(x => x.SchedulingPolicy).HasColumnName("SCHEDULING_POLICY").HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.PutawayPolicy).HasColumnName("PUTAWAY_POLICY").HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.PickingPolicy).HasColumnName("PICKING_POLICY").HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.LoadedTravelDistanceM).HasColumnName("LOADED_TRAVEL_DIST_M");
            e.Property(x => x.EmptyTravelDistanceM).HasColumnName("EMPTY_TRAVEL_DIST_M");
            e.Property(x => x.ExecutionSeconds).HasColumnName("EXECUTION_SECONDS");
            e.Property(x => x.ExceptionType).HasColumnName("EXCEPTION_TYPE").HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.ErrorMessage).HasColumnName("ERROR_MESSAGE").HasMaxLength(300);
            e.Property(x => x.CreatedAt).HasColumnName("CREATED_AT");
            e.Property(x => x.StartedAt).HasColumnName("STARTED_AT");
            e.Property(x => x.CompletedAt).HasColumnName("COMPLETED_AT");
            e.Ignore(x => x.TotalTravelDistanceM);
            e.HasIndex(x => new { x.Aisle, x.Status });
        });

        // TB_CRANE_STATUS
        modelBuilder.Entity<CraneStatus>(e =>
        {
            e.ToTable("TB_CRANE_STATUS");
            e.HasKey(x => x.CraneId);
            e.Property(x => x.CraneId).HasColumnName("CRANE_ID").HasMaxLength(16);
            e.Property(x => x.Aisle).HasColumnName("AISLE");
            e.Property(x => x.State).HasColumnName("STATE").HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.CurrentBay).HasColumnName("CURRENT_BAY");
            e.Property(x => x.CurrentLevel).HasColumnName("CURRENT_LEVEL");
            e.Property(x => x.TargetBay).HasColumnName("TARGET_BAY");
            e.Property(x => x.TargetLevel).HasColumnName("TARGET_LEVEL");
            e.Property(x => x.HasLoad).HasColumnName("HAS_LOAD");
            e.Property(x => x.CarryingSkuCode).HasColumnName("CARRYING_SKU_CODE").HasMaxLength(40);
            e.Property(x => x.ActiveTaskId).HasColumnName("ACTIVE_TASK_ID").HasMaxLength(40);
            e.Property(x => x.IsManualFault).HasColumnName("IS_MANUAL_FAULT");
            e.Property(x => x.AlarmMessage).HasColumnName("ALARM_MESSAGE").HasMaxLength(300);
            e.Property(x => x.SpeedX).HasColumnName("SPEED_X");
            e.Property(x => x.SpeedY).HasColumnName("SPEED_Y");
            e.Property(x => x.CumulativeTravelDistanceM).HasColumnName("CUMULATIVE_TRAVEL_DIST_M");
            e.Property(x => x.CumulativeEmptyDistanceM).HasColumnName("CUMULATIVE_EMPTY_DIST_M");
            e.Property(x => x.ActiveTimeSeconds).HasColumnName("ACTIVE_TIME_SECONDS");
            e.Property(x => x.TotalElapsedSeconds).HasColumnName("TOTAL_ELAPSED_SECONDS");
            e.Property(x => x.CompletedTaskCount).HasColumnName("COMPLETED_TASK_COUNT");
            e.Property(x => x.UpdatedAt).HasColumnName("UPDATED_AT");
            e.Ignore(x => x.UtilizationPercent);
        });

        // TB_EVENT_LOG
        modelBuilder.Entity<EventLog>(e =>
        {
            e.ToTable("TB_EVENT_LOG");
            e.HasKey(x => x.LogId);
            e.Property(x => x.LogId).HasColumnName("LOG_ID").ValueGeneratedOnAdd();
            e.Property(x => x.Timestamp).HasColumnName("TIMESTAMP");
            e.Property(x => x.Level).HasColumnName("LEVEL").HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Aisle).HasColumnName("AISLE");
            e.Property(x => x.Source).HasColumnName("SOURCE").HasMaxLength(40);
            e.Property(x => x.Message).HasColumnName("MESSAGE").HasMaxLength(500);
            e.HasIndex(x => x.Timestamp);
        });
    }
}
