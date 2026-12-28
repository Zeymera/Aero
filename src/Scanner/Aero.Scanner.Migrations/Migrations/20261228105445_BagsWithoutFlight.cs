using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aero.Scanner.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261228105445_BagsWithoutFlight : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<int>(
            name: "FlightId",
            schema: "ops",
            table: "DepartureFlightPassenger",
            type: "integer",
            nullable: true,
            oldClrType: typeof(int),
            oldType: "integer");

        migrationBuilder.AddColumn<string>(
            name: "PendingAirlineCode",
            schema: "ops",
            table: "DepartureFlightPassenger",
            type: "citext",
            maxLength: 6,
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "PendingFlightDay",
            schema: "ops",
            table: "DepartureFlightPassenger",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PendingFlightIataDate",
            schema: "ops",
            table: "DepartureFlightPassenger",
            type: "citext",
            maxLength: 5,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PendingFlightNumber",
            schema: "ops",
            table: "DepartureFlightPassenger",
            type: "citext",
            maxLength: 7,
            nullable: true);

        migrationBuilder.AlterColumn<int>(
            name: "FlightId",
            schema: "ops",
            table: "ArrivalFlightPassenger",
            type: "integer",
            nullable: true,
            oldClrType: typeof(int),
            oldType: "integer");

        migrationBuilder.AddColumn<string>(
            name: "PendingAirlineCode",
            schema: "ops",
            table: "ArrivalFlightPassenger",
            type: "citext",
            maxLength: 6,
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "PendingFlightDay",
            schema: "ops",
            table: "ArrivalFlightPassenger",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PendingFlightIataDate",
            schema: "ops",
            table: "ArrivalFlightPassenger",
            type: "citext",
            maxLength: 5,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PendingFlightNumber",
            schema: "ops",
            table: "ArrivalFlightPassenger",
            type: "citext",
            maxLength: 7,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_DepartureFlightPassenger_PendingAirlineCode_PendingFlightNu~",
            schema: "ops",
            table: "DepartureFlightPassenger",
            columns: new[] { "PendingAirlineCode", "PendingFlightNumber", "PendingFlightIataDate" });

        migrationBuilder.CreateIndex(
            name: "IX_ArrivalFlightPassenger_PendingAirlineCode_PendingFlightNumb~",
            schema: "ops",
            table: "ArrivalFlightPassenger",
            columns: new[] { "PendingAirlineCode", "PendingFlightNumber", "PendingFlightIataDate" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_DepartureFlightPassenger_PendingAirlineCode_PendingFlightNu~",
            schema: "ops",
            table: "DepartureFlightPassenger");

        migrationBuilder.DropIndex(
            name: "IX_ArrivalFlightPassenger_PendingAirlineCode_PendingFlightNumb~",
            schema: "ops",
            table: "ArrivalFlightPassenger");

        migrationBuilder.DropColumn(
            name: "PendingAirlineCode",
            schema: "ops",
            table: "DepartureFlightPassenger");

        migrationBuilder.DropColumn(
            name: "PendingFlightDay",
            schema: "ops",
            table: "DepartureFlightPassenger");

        migrationBuilder.DropColumn(
            name: "PendingFlightIataDate",
            schema: "ops",
            table: "DepartureFlightPassenger");

        migrationBuilder.DropColumn(
            name: "PendingFlightNumber",
            schema: "ops",
            table: "DepartureFlightPassenger");

        migrationBuilder.DropColumn(
            name: "PendingAirlineCode",
            schema: "ops",
            table: "ArrivalFlightPassenger");

        migrationBuilder.DropColumn(
            name: "PendingFlightDay",
            schema: "ops",
            table: "ArrivalFlightPassenger");

        migrationBuilder.DropColumn(
            name: "PendingFlightIataDate",
            schema: "ops",
            table: "ArrivalFlightPassenger");

        migrationBuilder.DropColumn(
            name: "PendingFlightNumber",
            schema: "ops",
            table: "ArrivalFlightPassenger");

        migrationBuilder.AlterColumn<int>(
            name: "FlightId",
            schema: "ops",
            table: "DepartureFlightPassenger",
            type: "integer",
            nullable: false,
            defaultValue: 0,
            oldClrType: typeof(int),
            oldType: "integer",
            oldNullable: true);

        migrationBuilder.AlterColumn<int>(
            name: "FlightId",
            schema: "ops",
            table: "ArrivalFlightPassenger",
            type: "integer",
            nullable: false,
            defaultValue: 0,
            oldClrType: typeof(int),
            oldType: "integer",
            oldNullable: true);
    }
}
