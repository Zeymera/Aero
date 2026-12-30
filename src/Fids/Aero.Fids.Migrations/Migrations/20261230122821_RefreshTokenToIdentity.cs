using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aero.Fids.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261230122821_RefreshTokenToIdentity : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_RefreshTokenSet_User_UserId",
            table: "RefreshTokenSet");

        migrationBuilder.DropPrimaryKey(
            name: "PK_RefreshTokenSet",
            table: "RefreshTokenSet");

        migrationBuilder.RenameTable(
            name: "RefreshTokenSet",
            newName: "RefreshToken",
            newSchema: "identity");

        // The identity sequence moved with the table but kept its old name; a new database names it after the table.
        migrationBuilder.Sql("ALTER SEQUENCE IF EXISTS identity.\"RefreshTokenSet_Id_seq\" RENAME TO \"RefreshToken_Id_seq\";");

        migrationBuilder.RenameIndex(
            name: "IX_RefreshTokenSet_UserId",
            schema: "identity",
            table: "RefreshToken",
            newName: "IX_RefreshToken_UserId");

        migrationBuilder.AddPrimaryKey(
            name: "PK_RefreshToken",
            schema: "identity",
            table: "RefreshToken",
            column: "Id");

        migrationBuilder.AddForeignKey(
            name: "FK_RefreshToken_User_UserId",
            schema: "identity",
            table: "RefreshToken",
            column: "UserId",
            principalSchema: "identity",
            principalTable: "User",
            principalColumn: "Id",
            onDelete: ReferentialAction.Cascade);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_RefreshToken_User_UserId",
            schema: "identity",
            table: "RefreshToken");

        migrationBuilder.DropPrimaryKey(
            name: "PK_RefreshToken",
            schema: "identity",
            table: "RefreshToken");

        migrationBuilder.RenameTable(
            name: "RefreshToken",
            schema: "identity",
            newName: "RefreshTokenSet",
            newSchema: "public");

        // The identity sequence moved with the table but kept its old name; a new database names it after the table.
        migrationBuilder.Sql("ALTER SEQUENCE IF EXISTS public.\"RefreshToken_Id_seq\" RENAME TO \"RefreshTokenSet_Id_seq\";");

        migrationBuilder.RenameIndex(
            name: "IX_RefreshToken_UserId",
            table: "RefreshTokenSet",
            newName: "IX_RefreshTokenSet_UserId");

        migrationBuilder.AddPrimaryKey(
            name: "PK_RefreshTokenSet",
            table: "RefreshTokenSet",
            column: "Id");

        migrationBuilder.AddForeignKey(
            name: "FK_RefreshTokenSet_User_UserId",
            table: "RefreshTokenSet",
            column: "UserId",
            principalSchema: "identity",
            principalTable: "User",
            principalColumn: "Id",
            onDelete: ReferentialAction.Cascade);
    }
}
