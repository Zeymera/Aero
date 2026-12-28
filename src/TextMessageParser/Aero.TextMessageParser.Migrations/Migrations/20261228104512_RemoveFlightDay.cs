using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aero.TextMessageParser.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261228104512_RemoveFlightDay : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_DepartureFlightEvents_Flight",
            schema: "ops",
            table: "DepartureFlightEvent");

        migrationBuilder.DropColumn(
            name: "FlightDay",
            schema: "ops",
            table: "DepartureFlightEvent");

        migrationBuilder.DropColumn(
            name: "FlightDay",
            schema: "ops",
            table: "DepartureBaggageEvent");

        migrationBuilder.DropColumn(
            name: "FlightDay",
            schema: "ops",
            table: "ArrivalBaggageEvent");

        migrationBuilder.CreateIndex(
            name: "IX_DepartureFlightEvents_Flight",
            schema: "ops",
            table: "DepartureFlightEvent",
            columns: new[] { "AirlineCode", "FlightNumber", "FlightDate", "Airport", "Id" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_DepartureFlightEvents_Flight",
            schema: "ops",
            table: "DepartureFlightEvent");

        migrationBuilder.AddColumn<DateOnly>(
            name: "FlightDay",
            schema: "ops",
            table: "DepartureFlightEvent",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "FlightDay",
            schema: "ops",
            table: "DepartureBaggageEvent",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "FlightDay",
            schema: "ops",
            table: "ArrivalBaggageEvent",
            type: "date",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_DepartureFlightEvents_Flight",
            schema: "ops",
            table: "DepartureFlightEvent",
            columns: new[] { "AirlineCode", "FlightNumber", "FlightDay", "FlightDate", "Airport", "Id" });
    }
}
