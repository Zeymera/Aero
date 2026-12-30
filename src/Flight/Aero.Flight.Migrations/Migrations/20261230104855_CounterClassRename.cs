using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aero.Flight.Migrations.Migrations;

/// <summary>
/// The counter class list and the class code of a counter allocation get their final names. Tables, column, index,
/// primary keys and the foreign key are renamed in place, so the rows (the seeded classes and every stored class code)
/// stay. A fresh database runs the earlier migrations first and ends up with the same names.
/// </summary>
public partial class _20261230104855_CounterClassRename : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_DepartureCounter_CheckinClass_CheckinClassCode",
            schema: "ops",
            table: "DepartureCounter");

        migrationBuilder.RenameTable(name: "CheckinClass", schema: "metadata", newName: "CounterClass", newSchema: "metadata");
        migrationBuilder.RenameTable(name: "CheckinClassAudit", schema: "audits", newName: "CounterClassAudit", newSchema: "audits");

        migrationBuilder.RenameColumn(name: "CheckinClassCode", schema: "ops", table: "DepartureCounter", newName: "CounterClassCode");

        migrationBuilder.RenameIndex(name: "IX_DepartureCounter_CheckinClassCode", schema: "ops", table: "DepartureCounter", newName: "IX_DepartureCounter_CounterClassCode");
        migrationBuilder.RenameIndex(name: "IX_CheckinClass_IsDefault", schema: "metadata", table: "CounterClass", newName: "IX_CounterClass_IsDefault");
        migrationBuilder.RenameIndex(name: "IX_CheckinClassAudit_Action_Timestamp", schema: "audits", table: "CounterClassAudit", newName: "IX_CounterClassAudit_Action_Timestamp");

        migrationBuilder.Sql("""
            ALTER TABLE metadata."CounterClass" RENAME CONSTRAINT "PK_CheckinClass" TO "PK_CounterClass";
            ALTER TABLE audits."CounterClassAudit" RENAME CONSTRAINT "PK_CheckinClassAudit" TO "PK_CounterClassAudit";
            """);

        migrationBuilder.AddForeignKey(
            name: "FK_DepartureCounter_CounterClass_CounterClassCode",
            schema: "ops",
            table: "DepartureCounter",
            column: "CounterClassCode",
            principalSchema: "metadata",
            principalTable: "CounterClass",
            principalColumn: "Code");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_DepartureCounter_CounterClass_CounterClassCode",
            schema: "ops",
            table: "DepartureCounter");

        migrationBuilder.Sql("""
            ALTER TABLE metadata."CounterClass" RENAME CONSTRAINT "PK_CounterClass" TO "PK_CheckinClass";
            ALTER TABLE audits."CounterClassAudit" RENAME CONSTRAINT "PK_CounterClassAudit" TO "PK_CheckinClassAudit";
            """);

        migrationBuilder.RenameIndex(name: "IX_CounterClassAudit_Action_Timestamp", schema: "audits", table: "CounterClassAudit", newName: "IX_CheckinClassAudit_Action_Timestamp");
        migrationBuilder.RenameIndex(name: "IX_CounterClass_IsDefault", schema: "metadata", table: "CounterClass", newName: "IX_CheckinClass_IsDefault");
        migrationBuilder.RenameIndex(name: "IX_DepartureCounter_CounterClassCode", schema: "ops", table: "DepartureCounter", newName: "IX_DepartureCounter_CheckinClassCode");

        migrationBuilder.RenameColumn(name: "CounterClassCode", schema: "ops", table: "DepartureCounter", newName: "CheckinClassCode");

        migrationBuilder.RenameTable(name: "CounterClassAudit", schema: "audits", newName: "CheckinClassAudit", newSchema: "audits");
        migrationBuilder.RenameTable(name: "CounterClass", schema: "metadata", newName: "CheckinClass", newSchema: "metadata");

        migrationBuilder.AddForeignKey(
            name: "FK_DepartureCounter_CheckinClass_CheckinClassCode",
            schema: "ops",
            table: "DepartureCounter",
            column: "CheckinClassCode",
            principalSchema: "metadata",
            principalTable: "CheckinClass",
            principalColumn: "Code");
    }
}
