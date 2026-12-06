using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayrollManagementSystem.Migrations
{
    /// <inheritdoc />
    public partial class AddPayConfiguration2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SalaryHistory_Employees_EmployeeId",
                table: "SalaryHistory");

            migrationBuilder.DropPrimaryKey(
                name: "PK_SalaryHistory",
                table: "SalaryHistory");

            migrationBuilder.RenameTable(
                name: "SalaryHistory",
                newName: "SalaryHistories");

            migrationBuilder.RenameIndex(
                name: "IX_SalaryHistory_EmployeeId_EffectiveDate",
                table: "SalaryHistories",
                newName: "IX_SalaryHistories_EmployeeId_EffectiveDate");

            migrationBuilder.AddPrimaryKey(
                name: "PK_SalaryHistories",
                table: "SalaryHistories",
                column: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_SalaryHistories_Employees_EmployeeId",
                table: "SalaryHistories",
                column: "EmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SalaryHistories_Employees_EmployeeId",
                table: "SalaryHistories");

            migrationBuilder.DropPrimaryKey(
                name: "PK_SalaryHistories",
                table: "SalaryHistories");

            migrationBuilder.RenameTable(
                name: "SalaryHistories",
                newName: "SalaryHistory");

            migrationBuilder.RenameIndex(
                name: "IX_SalaryHistories_EmployeeId_EffectiveDate",
                table: "SalaryHistory",
                newName: "IX_SalaryHistory_EmployeeId_EffectiveDate");

            migrationBuilder.AddPrimaryKey(
                name: "PK_SalaryHistory",
                table: "SalaryHistory",
                column: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_SalaryHistory_Employees_EmployeeId",
                table: "SalaryHistory",
                column: "EmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
