using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aero.Flight.Migrations.Migrations;

/// <summary>
/// The seeded texts of delay reason 87S and remark CIO now say counter. Seeders only add missing rows, so existing
/// databases get the new text here. A row is changed only while it still has the seeded text: a text edited by hand stays.
/// </summary>
public partial class _20261230120000_CounterWording : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            UPDATE metadata."DelayReason" SET "Description" = 'Lack of counters'
            WHERE "Code" = '87S' AND "Description" = 'Lack of check-in counters';
            UPDATE metadata."Remark" SET "Description" = 'Counter Open'
            WHERE "Code" = 'CIO' AND "Description" = 'Checkin Open';
            """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            UPDATE metadata."DelayReason" SET "Description" = 'Lack of check-in counters'
            WHERE "Code" = '87S' AND "Description" = 'Lack of counters';
            UPDATE metadata."Remark" SET "Description" = 'Checkin Open'
            WHERE "Code" = 'CIO' AND "Description" = 'Counter Open';
            """);
}
