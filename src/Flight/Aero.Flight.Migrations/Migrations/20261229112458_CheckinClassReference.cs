using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aero.Flight.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261229112458_CheckinClassReference : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "CheckinClassCode",
            schema: "ops",
            table: "DepartureCounter",
            type: "citext",
            maxLength: 10,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(10)",
            oldMaxLength: 10,
            oldNullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsActive",
            schema: "metadata",
            table: "CheckinClass",
            type: "boolean",
            nullable: false,
            defaultValue: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsDefault",
            schema: "metadata",
            table: "CheckinClass",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<int>(
            name: "SortOrder",
            schema: "metadata",
            table: "CheckinClass",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        // Existing allocations keep their value. Blank strings become NULL, and every other code already stored on a
        // counter allocation is added to the list (inactive, so it is not offered again) before the foreign key exists.
        migrationBuilder.Sql("""
            UPDATE ops."DepartureCounter" SET "CheckinClassCode" = NULL WHERE btrim("CheckinClassCode") = '';
            UPDATE ops."DepartureCounter" SET "CheckinClassCode" = btrim("CheckinClassCode") WHERE "CheckinClassCode" <> btrim("CheckinClassCode");

            INSERT INTO metadata."CheckinClass" ("Code", "Description", "SortOrder", "IsActive", "IsDefault", "CreatedAt", "CreatedBy")
            SELECT DISTINCT ON (lower(c."CheckinClassCode")) c."CheckinClassCode", left(c."CheckinClassCode", 50), 100, false, false, now(), 'migration'
            FROM ops."DepartureCounter" c
            WHERE c."CheckinClassCode" IS NOT NULL
              AND NOT EXISTS (SELECT 1 FROM metadata."CheckinClass" k WHERE lower(k."Code"::text) = lower(c."CheckinClassCode"));

            UPDATE metadata."CheckinClass" SET "SortOrder" = 10, "IsDefault" = true WHERE upper("Code"::text) = 'NORMAL';
            """);

        migrationBuilder.CreateIndex(
            name: "IX_DepartureCounter_CheckinClassCode",
            schema: "ops",
            table: "DepartureCounter",
            column: "CheckinClassCode");

        migrationBuilder.CreateIndex(
            name: "IX_CheckinClass_IsDefault",
            schema: "metadata",
            table: "CheckinClass",
            column: "IsDefault",
            unique: true,
            filter: "\"IsDefault\"");

        migrationBuilder.AddForeignKey(
            name: "FK_DepartureCounter_CheckinClass_CheckinClassCode",
            schema: "ops",
            table: "DepartureCounter",
            column: "CheckinClassCode",
            principalSchema: "metadata",
            principalTable: "CheckinClass",
            principalColumn: "Code");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_DepartureCounter_CheckinClass_CheckinClassCode",
            schema: "ops",
            table: "DepartureCounter");

        migrationBuilder.DropIndex(
            name: "IX_DepartureCounter_CheckinClassCode",
            schema: "ops",
            table: "DepartureCounter");

        migrationBuilder.DropIndex(
            name: "IX_CheckinClass_IsDefault",
            schema: "metadata",
            table: "CheckinClass");

        migrationBuilder.DropColumn(
            name: "IsActive",
            schema: "metadata",
            table: "CheckinClass");

        migrationBuilder.DropColumn(
            name: "IsDefault",
            schema: "metadata",
            table: "CheckinClass");

        migrationBuilder.DropColumn(
            name: "SortOrder",
            schema: "metadata",
            table: "CheckinClass");

        migrationBuilder.AlterColumn<string>(
            name: "CheckinClassCode",
            schema: "ops",
            table: "DepartureCounter",
            type: "character varying(10)",
            maxLength: 10,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "citext",
            oldMaxLength: 10,
            oldNullable: true);
    }
}
