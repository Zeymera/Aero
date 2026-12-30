using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Aero.Flight.Migrations.Migrations;

/// <summary>
/// Removes the Remark reference list, which no flight field, rule or message used. Down recreates the empty tables.
/// </summary>
public partial class _20261230130000_RemoveRemarkReference : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Remark",
            schema: "metadata");

        migrationBuilder.DropTable(
            name: "RemarkAudit",
            schema: "audits");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Remark",
            schema: "metadata",
            columns: table => new
            {
                Code = table.Column<string>(type: "citext", maxLength: 20, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Description = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                UpdatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Remark", x => x.Code);
            });

        migrationBuilder.CreateTable(
            name: "RemarkAudit",
            schema: "audits",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                PrimaryKey = table.Column<string>(type: "jsonb", nullable: false),
                Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RemarkAudit", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_RemarkAudit_Action_Timestamp",
            schema: "audits",
            table: "RemarkAudit",
            columns: new[] { "Action", "Timestamp" });
    }
}
