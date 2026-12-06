using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayrollManagementSystem.Migrations
{
    /// <inheritdoc />
    public partial class AddPayrollRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Payslip_Employees_EmployeeId",
                table: "Payslip");

            migrationBuilder.DropForeignKey(
                name: "FK_Payslip_PayrollRun_PayrollRunId",
                table: "Payslip");

            migrationBuilder.DropForeignKey(
                name: "FK_PayslipLine_Payslip_PayslipId",
                table: "PayslipLine");

            migrationBuilder.DropPrimaryKey(
                name: "PK_PayslipLine",
                table: "PayslipLine");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Payslip",
                table: "Payslip");

            migrationBuilder.DropPrimaryKey(
                name: "PK_PayrollRun",
                table: "PayrollRun");

            migrationBuilder.RenameTable(
                name: "PayslipLine",
                newName: "PayslipLines");

            migrationBuilder.RenameTable(
                name: "Payslip",
                newName: "Payslips");

            migrationBuilder.RenameTable(
                name: "PayrollRun",
                newName: "PayrollRuns");

            migrationBuilder.RenameIndex(
                name: "IX_PayslipLine_PayslipId",
                table: "PayslipLines",
                newName: "IX_PayslipLines_PayslipId");

            migrationBuilder.RenameIndex(
                name: "IX_Payslip_PayrollRunId_EmployeeId",
                table: "Payslips",
                newName: "IX_Payslips_PayrollRunId_EmployeeId");

            migrationBuilder.RenameIndex(
                name: "IX_Payslip_EmployeeId",
                table: "Payslips",
                newName: "IX_Payslips_EmployeeId");

            migrationBuilder.AddPrimaryKey(
                name: "PK_PayslipLines",
                table: "PayslipLines",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Payslips",
                table: "Payslips",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_PayrollRuns",
                table: "PayrollRuns",
                column: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_PayslipLines_Payslips_PayslipId",
                table: "PayslipLines",
                column: "PayslipId",
                principalTable: "Payslips",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Payslips_Employees_EmployeeId",
                table: "Payslips",
                column: "EmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Payslips_PayrollRuns_PayrollRunId",
                table: "Payslips",
                column: "PayrollRunId",
                principalTable: "PayrollRuns",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PayslipLines_Payslips_PayslipId",
                table: "PayslipLines");

            migrationBuilder.DropForeignKey(
                name: "FK_Payslips_Employees_EmployeeId",
                table: "Payslips");

            migrationBuilder.DropForeignKey(
                name: "FK_Payslips_PayrollRuns_PayrollRunId",
                table: "Payslips");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Payslips",
                table: "Payslips");

            migrationBuilder.DropPrimaryKey(
                name: "PK_PayslipLines",
                table: "PayslipLines");

            migrationBuilder.DropPrimaryKey(
                name: "PK_PayrollRuns",
                table: "PayrollRuns");

            migrationBuilder.RenameTable(
                name: "Payslips",
                newName: "Payslip");

            migrationBuilder.RenameTable(
                name: "PayslipLines",
                newName: "PayslipLine");

            migrationBuilder.RenameTable(
                name: "PayrollRuns",
                newName: "PayrollRun");

            migrationBuilder.RenameIndex(
                name: "IX_Payslips_PayrollRunId_EmployeeId",
                table: "Payslip",
                newName: "IX_Payslip_PayrollRunId_EmployeeId");

            migrationBuilder.RenameIndex(
                name: "IX_Payslips_EmployeeId",
                table: "Payslip",
                newName: "IX_Payslip_EmployeeId");

            migrationBuilder.RenameIndex(
                name: "IX_PayslipLines_PayslipId",
                table: "PayslipLine",
                newName: "IX_PayslipLine_PayslipId");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Payslip",
                table: "Payslip",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_PayslipLine",
                table: "PayslipLine",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_PayrollRun",
                table: "PayrollRun",
                column: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Payslip_Employees_EmployeeId",
                table: "Payslip",
                column: "EmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Payslip_PayrollRun_PayrollRunId",
                table: "Payslip",
                column: "PayrollRunId",
                principalTable: "PayrollRun",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_PayslipLine_Payslip_PayslipId",
                table: "PayslipLine",
                column: "PayslipId",
                principalTable: "Payslip",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
