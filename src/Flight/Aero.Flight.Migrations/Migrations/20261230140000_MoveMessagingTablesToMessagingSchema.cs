using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aero.Flight.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261230140000_MoveMessagingTablesToMessagingSchema : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "messaging");

        migrationBuilder.RenameTable(
            name: "OutboxMessage",
            schema: "ops",
            newName: "OutboxMessage",
            newSchema: "messaging");

        migrationBuilder.RenameTable(
            name: "InboxMessage",
            schema: "ops",
            newName: "InboxMessage",
            newSchema: "messaging");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameTable(
            name: "OutboxMessage",
            schema: "messaging",
            newName: "OutboxMessage",
            newSchema: "ops");

        migrationBuilder.RenameTable(
            name: "InboxMessage",
            schema: "messaging",
            newName: "InboxMessage",
            newSchema: "ops");
    }
}
