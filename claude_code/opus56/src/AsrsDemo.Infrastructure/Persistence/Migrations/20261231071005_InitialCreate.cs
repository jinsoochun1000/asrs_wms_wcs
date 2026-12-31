using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AsrsDemo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Alarm",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Code = table.Column<string>(type: "TEXT", nullable: false),
                    CraneNo = table.Column<int>(type: "INTEGER", nullable: true),
                    TaskNo = table.Column<string>(type: "TEXT", nullable: true),
                    Severity = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    AckAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ClearedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ActionNote = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Alarm", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Crane",
                columns: table => new
                {
                    CraneNo = table.Column<int>(type: "INTEGER", nullable: false),
                    Mode = table.Column<string>(type: "TEXT", nullable: false),
                    State = table.Column<string>(type: "TEXT", nullable: false),
                    CurrentBay = table.Column<double>(type: "REAL", nullable: false),
                    CurrentLevel = table.Column<double>(type: "REAL", nullable: false),
                    LoadedLpn = table.Column<string>(type: "TEXT", nullable: true),
                    CurrentTaskNo = table.Column<string>(type: "TEXT", nullable: true),
                    TotalDistance = table.Column<double>(type: "REAL", nullable: false),
                    TotalCycles = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Crane", x => x.CraneNo);
                });

            migrationBuilder.CreateTable(
                name: "CraneEventLog",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CraneNo = table.Column<int>(type: "INTEGER", nullable: false),
                    State = table.Column<string>(type: "TEXT", nullable: false),
                    Bay = table.Column<double>(type: "REAL", nullable: false),
                    Level = table.Column<double>(type: "REAL", nullable: false),
                    TaskNo = table.Column<string>(type: "TEXT", nullable: true),
                    OccurredAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CraneEventLog", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Item",
                columns: table => new
                {
                    ItemCode = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    AbcClass = table.Column<string>(type: "TEXT", nullable: false),
                    UnitWeight = table.Column<double>(type: "REAL", nullable: false),
                    QtyPerPallet = table.Column<int>(type: "INTEGER", nullable: false),
                    HeightClass = table.Column<string>(type: "TEXT", nullable: false),
                    ShelfLifeDays = table.Column<int>(type: "INTEGER", nullable: true),
                    SafetyStock = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Item", x => x.ItemCode);
                });

            migrationBuilder.CreateTable(
                name: "Location",
                columns: table => new
                {
                    LocationCode = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    Aisle = table.Column<int>(type: "INTEGER", nullable: false),
                    Side = table.Column<string>(type: "TEXT", nullable: false),
                    Bay = table.Column<int>(type: "INTEGER", nullable: false),
                    Level = table.Column<int>(type: "INTEGER", nullable: false),
                    Depth = table.Column<int>(type: "INTEGER", nullable: false),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    IsBlocked = table.Column<bool>(type: "INTEGER", nullable: false),
                    BlockReason = table.Column<string>(type: "TEXT", nullable: true),
                    MaxWeight = table.Column<double>(type: "REAL", nullable: false),
                    HeightClass = table.Column<string>(type: "TEXT", nullable: false),
                    Zone = table.Column<string>(type: "TEXT", nullable: false),
                    Version = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Location", x => x.LocationCode);
                });

            migrationBuilder.CreateTable(
                name: "StockTransaction",
                columns: table => new
                {
                    TxNo = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TxType = table.Column<string>(type: "TEXT", nullable: false),
                    Lpn = table.Column<string>(type: "TEXT", nullable: false),
                    ItemCode = table.Column<string>(type: "TEXT", nullable: false),
                    Qty = table.Column<int>(type: "INTEGER", nullable: false),
                    FromPos = table.Column<string>(type: "TEXT", nullable: true),
                    ToPos = table.Column<string>(type: "TEXT", nullable: true),
                    TaskNo = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockTransaction", x => x.TxNo);
                });

            migrationBuilder.CreateTable(
                name: "SystemSetting",
                columns: table => new
                {
                    Key = table.Column<string>(type: "TEXT", nullable: false),
                    Value = table.Column<string>(type: "TEXT", nullable: false),
                    Description = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SystemSetting", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "WorkOrder",
                columns: table => new
                {
                    OrderNo = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    OrderType = table.Column<string>(type: "TEXT", nullable: false),
                    Priority = table.Column<int>(type: "INTEGER", nullable: false),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    RequestedBy = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkOrder", x => x.OrderNo);
                });

            migrationBuilder.CreateTable(
                name: "Pallet",
                columns: table => new
                {
                    Lpn = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    ItemCode = table.Column<string>(type: "TEXT", nullable: false),
                    LotNo = table.Column<string>(type: "TEXT", nullable: false),
                    Qty = table.Column<int>(type: "INTEGER", nullable: false),
                    Weight = table.Column<double>(type: "REAL", nullable: false),
                    InboundAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ExpireDate = table.Column<DateTime>(type: "TEXT", nullable: true),
                    HoldFlag = table.Column<bool>(type: "INTEGER", nullable: false),
                    LocationCode = table.Column<string>(type: "TEXT", nullable: true),
                    PositionType = table.Column<string>(type: "TEXT", nullable: false),
                    Version = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Pallet", x => x.Lpn);
                    table.ForeignKey(
                        name: "FK_Pallet_Item_ItemCode",
                        column: x => x.ItemCode,
                        principalTable: "Item",
                        principalColumn: "ItemCode",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Pallet_Location_LocationCode",
                        column: x => x.LocationCode,
                        principalTable: "Location",
                        principalColumn: "LocationCode",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WorkOrderLine",
                columns: table => new
                {
                    OrderNo = table.Column<string>(type: "TEXT", nullable: false),
                    LineNo = table.Column<int>(type: "INTEGER", nullable: false),
                    ItemCode = table.Column<string>(type: "TEXT", nullable: false),
                    LotNo = table.Column<string>(type: "TEXT", nullable: true),
                    PalletQty = table.Column<int>(type: "INTEGER", nullable: false),
                    AllocatedQty = table.Column<int>(type: "INTEGER", nullable: false),
                    CompletedQty = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkOrderLine", x => new { x.OrderNo, x.LineNo });
                    table.ForeignKey(
                        name: "FK_WorkOrderLine_Item_ItemCode",
                        column: x => x.ItemCode,
                        principalTable: "Item",
                        principalColumn: "ItemCode",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkOrderLine_WorkOrder_OrderNo",
                        column: x => x.OrderNo,
                        principalTable: "WorkOrder",
                        principalColumn: "OrderNo",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WorkTask",
                columns: table => new
                {
                    TaskNo = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    TaskType = table.Column<string>(type: "TEXT", nullable: false),
                    OrderNo = table.Column<string>(type: "TEXT", nullable: true),
                    OrderLineNo = table.Column<int>(type: "INTEGER", nullable: true),
                    Lpn = table.Column<string>(type: "TEXT", nullable: false),
                    FromPos = table.Column<string>(type: "TEXT", nullable: false),
                    ToPos = table.Column<string>(type: "TEXT", nullable: false),
                    CraneNo = table.Column<int>(type: "INTEGER", nullable: false),
                    Priority = table.Column<int>(type: "INTEGER", nullable: false),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkTask", x => x.TaskNo);
                    table.ForeignKey(
                        name: "FK_WorkTask_Crane_CraneNo",
                        column: x => x.CraneNo,
                        principalTable: "Crane",
                        principalColumn: "CraneNo",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkTask_Pallet_Lpn",
                        column: x => x.Lpn,
                        principalTable: "Pallet",
                        principalColumn: "Lpn",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkTask_WorkOrderLine_OrderNo_OrderLineNo",
                        columns: x => new { x.OrderNo, x.OrderLineNo },
                        principalTable: "WorkOrderLine",
                        principalColumns: new[] { "OrderNo", "LineNo" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Alarm_OccurredAt",
                table: "Alarm",
                column: "OccurredAt");

            migrationBuilder.CreateIndex(
                name: "IX_Alarm_Status",
                table: "Alarm",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_CraneEventLog_OccurredAt",
                table: "CraneEventLog",
                column: "OccurredAt");

            migrationBuilder.CreateIndex(
                name: "IX_Location_Aisle_Side_Bay_Level_Depth",
                table: "Location",
                columns: new[] { "Aisle", "Side", "Bay", "Level", "Depth" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Pallet_ItemCode",
                table: "Pallet",
                column: "ItemCode");

            migrationBuilder.CreateIndex(
                name: "IX_Pallet_LocationCode",
                table: "Pallet",
                column: "LocationCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Pallet_LotNo",
                table: "Pallet",
                column: "LotNo");

            migrationBuilder.CreateIndex(
                name: "IX_StockTransaction_CreatedAt",
                table: "StockTransaction",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_StockTransaction_ItemCode",
                table: "StockTransaction",
                column: "ItemCode");

            migrationBuilder.CreateIndex(
                name: "IX_WorkOrder_CreatedAt",
                table: "WorkOrder",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_WorkOrderLine_ItemCode",
                table: "WorkOrderLine",
                column: "ItemCode");

            migrationBuilder.CreateIndex(
                name: "IX_WorkTask_CraneNo_Status",
                table: "WorkTask",
                columns: new[] { "CraneNo", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkTask_Lpn",
                table: "WorkTask",
                column: "Lpn");

            migrationBuilder.CreateIndex(
                name: "IX_WorkTask_OrderNo_OrderLineNo",
                table: "WorkTask",
                columns: new[] { "OrderNo", "OrderLineNo" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Alarm");

            migrationBuilder.DropTable(
                name: "CraneEventLog");

            migrationBuilder.DropTable(
                name: "StockTransaction");

            migrationBuilder.DropTable(
                name: "SystemSetting");

            migrationBuilder.DropTable(
                name: "WorkTask");

            migrationBuilder.DropTable(
                name: "Crane");

            migrationBuilder.DropTable(
                name: "Pallet");

            migrationBuilder.DropTable(
                name: "WorkOrderLine");

            migrationBuilder.DropTable(
                name: "Location");

            migrationBuilder.DropTable(
                name: "Item");

            migrationBuilder.DropTable(
                name: "WorkOrder");
        }
    }
}
