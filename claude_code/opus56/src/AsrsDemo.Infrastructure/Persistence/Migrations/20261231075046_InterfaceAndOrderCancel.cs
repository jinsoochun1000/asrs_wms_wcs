using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AsrsDemo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InterfaceAndOrderCancel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CancelRequested",
                table: "WorkOrder",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "IF_WCS_TO_WMS",
                columns: table => new
                {
                    Seq = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    MessageId = table.Column<Guid>(type: "TEXT", nullable: false),
                    MessageType = table.Column<string>(type: "TEXT", nullable: false),
                    TaskNo = table.Column<string>(type: "TEXT", nullable: false),
                    Payload = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    RetryCount = table.Column<int>(type: "INTEGER", nullable: false),
                    ErrorMessage = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ProcessedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IF_WCS_TO_WMS", x => x.Seq);
                });

            migrationBuilder.CreateTable(
                name: "IF_WMS_TO_WCS",
                columns: table => new
                {
                    Seq = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    MessageId = table.Column<Guid>(type: "TEXT", nullable: false),
                    MessageType = table.Column<string>(type: "TEXT", nullable: false),
                    TaskNo = table.Column<string>(type: "TEXT", nullable: false),
                    Payload = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    RetryCount = table.Column<int>(type: "INTEGER", nullable: false),
                    ErrorMessage = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ProcessedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IF_WMS_TO_WCS", x => x.Seq);
                });

            migrationBuilder.CreateIndex(
                name: "IX_IF_WCS_TO_WMS_MessageId",
                table: "IF_WCS_TO_WMS",
                column: "MessageId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IF_WCS_TO_WMS_Status",
                table: "IF_WCS_TO_WMS",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_IF_WMS_TO_WCS_MessageId",
                table: "IF_WMS_TO_WCS",
                column: "MessageId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IF_WMS_TO_WCS_Status",
                table: "IF_WMS_TO_WCS",
                column: "Status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IF_WCS_TO_WMS");

            migrationBuilder.DropTable(
                name: "IF_WMS_TO_WCS");

            migrationBuilder.DropColumn(
                name: "CancelRequested",
                table: "WorkOrder");
        }
    }
}
