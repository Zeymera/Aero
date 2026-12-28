using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aero.Flight.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261228092740_FlightTypeCategory : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Category",
            schema: "metadata",
            table: "FlightType",
            type: "character varying(1)",
            maxLength: 1,
            nullable: false,
            defaultValue: "P");

        // Existing rows are not re-seeded, so set them here. P passenger, F freight and mail, O other.
        migrationBuilder.Sql("""
            UPDATE metadata."FlightType" SET "Category" = 'F' WHERE upper("Code") IN ('A', 'F', 'H', 'M');
            UPDATE metadata."FlightType" SET "Category" = 'O' WHERE upper("Code") IN ('D', 'E', 'I', 'K', 'N', 'P', 'T', 'V', 'W', 'X');
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Category",
            schema: "metadata",
            table: "FlightType");
    }
}
