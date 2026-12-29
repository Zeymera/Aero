using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Aero.Fids.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261229111414_DisplayClientGroups : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DisplayClientGroup",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                ParentId = table.Column<long>(type: "bigint", nullable: true),
                SortOrder = table.Column<int>(type: "integer", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DisplayClientGroup", x => x.Id);
                table.ForeignKey(
                    name: "FK_DisplayClientGroup_DisplayClientGroup_ParentId",
                    column: x => x.ParentId,
                    principalTable: "DisplayClientGroup",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DisplayClientGroup_ParentId_Name",
            table: "DisplayClientGroup",
            columns: new[] { "ParentId", "Name" },
            unique: true);

        // The root group of the tenant, which every existing client lands in. DisplayClientGroup.RootName.
        migrationBuilder.Sql(
            "INSERT INTO \"DisplayClientGroup\" (\"Name\", \"ParentId\", \"SortOrder\", \"CreatedAt\") VALUES ('All clients', NULL, 0, now());");

        // Added empty, filled with the root, then made required, so existing rows never see a group id that does not exist.
        migrationBuilder.AddColumn<long>(
            name: "GroupId",
            table: "DisplayClient",
            type: "bigint",
            nullable: true);

        migrationBuilder.Sql(
            "UPDATE \"DisplayClient\" SET \"GroupId\" = (SELECT \"Id\" FROM \"DisplayClientGroup\" WHERE \"ParentId\" IS NULL ORDER BY \"Id\" LIMIT 1);");

        migrationBuilder.AlterColumn<long>(
            name: "GroupId",
            table: "DisplayClient",
            type: "bigint",
            nullable: false,
            oldClrType: typeof(long),
            oldType: "bigint",
            oldNullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_DisplayClient_GroupId",
            table: "DisplayClient",
            column: "GroupId");

        migrationBuilder.AddForeignKey(
            name: "FK_DisplayClient_DisplayClientGroup_GroupId",
            table: "DisplayClient",
            column: "GroupId",
            principalTable: "DisplayClientGroup",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_DisplayClient_DisplayClientGroup_GroupId",
            table: "DisplayClient");

        migrationBuilder.DropIndex(
            name: "IX_DisplayClient_GroupId",
            table: "DisplayClient");

        migrationBuilder.DropColumn(
            name: "GroupId",
            table: "DisplayClient");

        migrationBuilder.DropTable(
            name: "DisplayClientGroup");
    }
}
