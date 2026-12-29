using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aero.Flight.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261229125938_RemoveDepartureAtd : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Atd",
            schema: "ops",
            table: "DepartureFlight");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "Atd",
            schema: "ops",
            table: "DepartureFlight",
            type: "timestamp with time zone",
            nullable: true);
    }
}
