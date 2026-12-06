using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayrollManagementSystem.Migrations
{
    /// <inheritdoc />
    public partial class AddBranding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BorderRadius",
                table: "PayrollSettings",
                type: "INTEGER",
                nullable: false,
                defaultValue: 12);

            migrationBuilder.AddColumn<string>(
                name: "FontFamily",
                table: "PayrollSettings",
                type: "TEXT",
                maxLength: 40,
                nullable: false,
                defaultValue: "Inter");

            migrationBuilder.AddColumn<string>(
                name: "LogoDataUrl",
                table: "PayrollSettings",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "PrimaryColor",
                table: "PayrollSettings",
                type: "TEXT",
                maxLength: 7,
                nullable: false,
                defaultValue: "#4F46E5");

            migrationBuilder.AddColumn<string>(
                name: "SecondaryColor",
                table: "PayrollSettings",
                type: "TEXT",
                maxLength: 7,
                nullable: false,
                defaultValue: "#0EA5E9");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BorderRadius",
                table: "PayrollSettings");

            migrationBuilder.DropColumn(
                name: "FontFamily",
                table: "PayrollSettings");

            migrationBuilder.DropColumn(
                name: "LogoDataUrl",
                table: "PayrollSettings");

            migrationBuilder.DropColumn(
                name: "PrimaryColor",
                table: "PayrollSettings");

            migrationBuilder.DropColumn(
                name: "SecondaryColor",
                table: "PayrollSettings");
        }
    }
}
