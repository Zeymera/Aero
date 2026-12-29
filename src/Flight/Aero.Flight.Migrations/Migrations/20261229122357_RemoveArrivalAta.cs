using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aero.Flight.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261229122357_RemoveArrivalAta : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Ata",
            schema: "ops",
            table: "ArrivalFlight");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "Ata",
            schema: "ops",
            table: "ArrivalFlight",
            type: "timestamp with time zone",
            nullable: true);
    }
}
