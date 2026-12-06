using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayrollManagementSystem.Migrations
{
    /// <inheritdoc />
    public partial class AddUserPreferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CompactDensity",
                table: "UserAccounts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ReduceMotion",
                table: "UserAccounts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "SidebarCollapsed",
                table: "UserAccounts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "ThemePreference",
                table: "UserAccounts",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CompactDensity",
                table: "UserAccounts");

            migrationBuilder.DropColumn(
                name: "ReduceMotion",
                table: "UserAccounts");

            migrationBuilder.DropColumn(
                name: "SidebarCollapsed",
                table: "UserAccounts");

            migrationBuilder.DropColumn(
                name: "ThemePreference",
                table: "UserAccounts");
        }
    }
}
