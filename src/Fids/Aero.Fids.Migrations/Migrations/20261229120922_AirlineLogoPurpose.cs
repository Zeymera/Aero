using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aero.Fids.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261229120922_AirlineLogoPurpose : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_AirlineLogo_AirlineCode_SizeName",
            table: "AirlineLogo");

        migrationBuilder.AddColumn<string>(
            name: "DefaultText",
            table: "AirlineLogo",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "Kind",
            table: "AirlineLogo",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "Purpose",
            table: "AirlineLogo",
            type: "character varying(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "");

        migrationBuilder.CreateTable(
            name: "AirlineLogoText",
            columns: table => new
            {
                AirlineLogoId = table.Column<long>(type: "bigint", nullable: false),
                LanguageCode = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                Text = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AirlineLogoText", x => new { x.AirlineLogoId, x.LanguageCode });
                table.ForeignKey(
                    name: "FK_AirlineLogoText_AirlineLogo_AirlineLogoId",
                    column: x => x.AirlineLogoId,
                    principalTable: "AirlineLogo",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AirlineLogo_AirlineCode_SizeName_Purpose",
            table: "AirlineLogo",
            columns: new[] { "AirlineCode", "SizeName", "Purpose" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AirlineLogoText");

        migrationBuilder.DropIndex(
            name: "IX_AirlineLogo_AirlineCode_SizeName_Purpose",
            table: "AirlineLogo");

        migrationBuilder.DropColumn(
            name: "DefaultText",
            table: "AirlineLogo");

        migrationBuilder.DropColumn(
            name: "Kind",
            table: "AirlineLogo");

        migrationBuilder.DropColumn(
            name: "Purpose",
            table: "AirlineLogo");

        migrationBuilder.CreateIndex(
            name: "IX_AirlineLogo_AirlineCode_SizeName",
            table: "AirlineLogo",
            columns: new[] { "AirlineCode", "SizeName" },
            unique: true);
    }
}
