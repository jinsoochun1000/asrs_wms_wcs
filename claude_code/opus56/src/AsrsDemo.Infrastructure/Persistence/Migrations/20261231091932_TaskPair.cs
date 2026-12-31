using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AsrsDemo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TaskPair : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PairTaskNo",
                table: "WorkTask",
                type: "TEXT",
                maxLength: 40,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PairTaskNo",
                table: "WorkTask");
        }
    }
}
