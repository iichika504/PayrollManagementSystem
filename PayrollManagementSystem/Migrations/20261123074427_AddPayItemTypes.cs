using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayrollManagementSystem.Migrations
{
    /// <inheritdoc />
    public partial class AddPayItemTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EmployeePayItem_Employees_EmployeeId",
                table: "EmployeePayItem");

            migrationBuilder.DropForeignKey(
                name: "FK_EmployeePayItem_PayItemType_PayItemTypeId",
                table: "EmployeePayItem");

            migrationBuilder.DropPrimaryKey(
                name: "PK_PayItemType",
                table: "PayItemType");

            migrationBuilder.DropPrimaryKey(
                name: "PK_EmployeePayItem",
                table: "EmployeePayItem");

            migrationBuilder.RenameTable(
                name: "PayItemType",
                newName: "PayItemTypes");

            migrationBuilder.RenameTable(
                name: "EmployeePayItem",
                newName: "EmployeePayItems");

            migrationBuilder.RenameIndex(
                name: "IX_EmployeePayItem_PayItemTypeId",
                table: "EmployeePayItems",
                newName: "IX_EmployeePayItems_PayItemTypeId");

            migrationBuilder.RenameIndex(
                name: "IX_EmployeePayItem_EmployeeId",
                table: "EmployeePayItems",
                newName: "IX_EmployeePayItems_EmployeeId");

            migrationBuilder.AddPrimaryKey(
                name: "PK_PayItemTypes",
                table: "PayItemTypes",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_EmployeePayItems",
                table: "EmployeePayItems",
                column: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_EmployeePayItems_Employees_EmployeeId",
                table: "EmployeePayItems",
                column: "EmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_EmployeePayItems_PayItemTypes_PayItemTypeId",
                table: "EmployeePayItems",
                column: "PayItemTypeId",
                principalTable: "PayItemTypes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EmployeePayItems_Employees_EmployeeId",
                table: "EmployeePayItems");

            migrationBuilder.DropForeignKey(
                name: "FK_EmployeePayItems_PayItemTypes_PayItemTypeId",
                table: "EmployeePayItems");

            migrationBuilder.DropPrimaryKey(
                name: "PK_PayItemTypes",
                table: "PayItemTypes");

            migrationBuilder.DropPrimaryKey(
                name: "PK_EmployeePayItems",
                table: "EmployeePayItems");

            migrationBuilder.RenameTable(
                name: "PayItemTypes",
                newName: "PayItemType");

            migrationBuilder.RenameTable(
                name: "EmployeePayItems",
                newName: "EmployeePayItem");

            migrationBuilder.RenameIndex(
                name: "IX_EmployeePayItems_PayItemTypeId",
                table: "EmployeePayItem",
                newName: "IX_EmployeePayItem_PayItemTypeId");

            migrationBuilder.RenameIndex(
                name: "IX_EmployeePayItems_EmployeeId",
                table: "EmployeePayItem",
                newName: "IX_EmployeePayItem_EmployeeId");

            migrationBuilder.AddPrimaryKey(
                name: "PK_PayItemType",
                table: "PayItemType",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_EmployeePayItem",
                table: "EmployeePayItem",
                column: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_EmployeePayItem_Employees_EmployeeId",
                table: "EmployeePayItem",
                column: "EmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_EmployeePayItem_PayItemType_PayItemTypeId",
                table: "EmployeePayItem",
                column: "PayItemTypeId",
                principalTable: "PayItemType",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
