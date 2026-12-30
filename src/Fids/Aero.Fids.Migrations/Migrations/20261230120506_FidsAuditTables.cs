using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Aero.Fids.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261230120506_FidsAuditTables : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "audits");

        migrationBuilder.CreateTable(
            name: "AeroConfigurationAudit",
            schema: "audits",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PrimaryKey = table.Column<string>(type: "jsonb", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AeroConfigurationAudit", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "AirlineLogoAudit",
            schema: "audits",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PrimaryKey = table.Column<string>(type: "jsonb", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AirlineLogoAudit", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "AirlineLogoTextAudit",
            schema: "audits",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PrimaryKey = table.Column<string>(type: "jsonb", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AirlineLogoTextAudit", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "DisplayClientAudit",
            schema: "audits",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PrimaryKey = table.Column<string>(type: "jsonb", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DisplayClientAudit", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "DisplayClientGroupAudit",
            schema: "audits",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PrimaryKey = table.Column<string>(type: "jsonb", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DisplayClientGroupAudit", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "FidsSettingAudit",
            schema: "audits",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PrimaryKey = table.Column<string>(type: "jsonb", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FidsSettingAudit", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "FieldMappingAudit",
            schema: "audits",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PrimaryKey = table.Column<string>(type: "jsonb", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FieldMappingAudit", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "FlightTypeMappingAudit",
            schema: "audits",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PrimaryKey = table.Column<string>(type: "jsonb", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FlightTypeMappingAudit", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "PermissionAudit",
            schema: "audits",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PrimaryKey = table.Column<string>(type: "jsonb", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PermissionAudit", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "RoleAudit",
            schema: "audits",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PrimaryKey = table.Column<string>(type: "jsonb", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RoleAudit", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ScreenDesignAudit",
            schema: "audits",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PrimaryKey = table.Column<string>(type: "jsonb", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ScreenDesignAudit", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ScreenDesignFileAudit",
            schema: "audits",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PrimaryKey = table.Column<string>(type: "jsonb", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ScreenDesignFileAudit", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ScreenDesignVersionAudit",
            schema: "audits",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PrimaryKey = table.Column<string>(type: "jsonb", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ScreenDesignVersionAudit", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ScreenLanguageAudit",
            schema: "audits",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PrimaryKey = table.Column<string>(type: "jsonb", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ScreenLanguageAudit", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ScreenTranslationAudit",
            schema: "audits",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PrimaryKey = table.Column<string>(type: "jsonb", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ScreenTranslationAudit", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "SignageImageAudit",
            schema: "audits",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PrimaryKey = table.Column<string>(type: "jsonb", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SignageImageAudit", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "StatusMappingAudit",
            schema: "audits",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PrimaryKey = table.Column<string>(type: "jsonb", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StatusMappingAudit", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "UserAudit",
            schema: "audits",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PrimaryKey = table.Column<string>(type: "jsonb", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserAudit", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "UserRoleAudit",
            schema: "audits",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PrimaryKey = table.Column<string>(type: "jsonb", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserRoleAudit", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AeroConfigurationAudit_Action_Timestamp",
            schema: "audits",
            table: "AeroConfigurationAudit",
            columns: new[] { "Action", "Timestamp" });

        migrationBuilder.CreateIndex(
            name: "IX_AirlineLogoAudit_Action_Timestamp",
            schema: "audits",
            table: "AirlineLogoAudit",
            columns: new[] { "Action", "Timestamp" });

        migrationBuilder.CreateIndex(
            name: "IX_AirlineLogoTextAudit_Action_Timestamp",
            schema: "audits",
            table: "AirlineLogoTextAudit",
            columns: new[] { "Action", "Timestamp" });

        migrationBuilder.CreateIndex(
            name: "IX_DisplayClientAudit_Action_Timestamp",
            schema: "audits",
            table: "DisplayClientAudit",
            columns: new[] { "Action", "Timestamp" });

        migrationBuilder.CreateIndex(
            name: "IX_DisplayClientGroupAudit_Action_Timestamp",
            schema: "audits",
            table: "DisplayClientGroupAudit",
            columns: new[] { "Action", "Timestamp" });

        migrationBuilder.CreateIndex(
            name: "IX_FidsSettingAudit_Action_Timestamp",
            schema: "audits",
            table: "FidsSettingAudit",
            columns: new[] { "Action", "Timestamp" });

        migrationBuilder.CreateIndex(
            name: "IX_FieldMappingAudit_Action_Timestamp",
            schema: "audits",
            table: "FieldMappingAudit",
            columns: new[] { "Action", "Timestamp" });

        migrationBuilder.CreateIndex(
            name: "IX_FlightTypeMappingAudit_Action_Timestamp",
            schema: "audits",
            table: "FlightTypeMappingAudit",
            columns: new[] { "Action", "Timestamp" });

        migrationBuilder.CreateIndex(
            name: "IX_PermissionAudit_Action_Timestamp",
            schema: "audits",
            table: "PermissionAudit",
            columns: new[] { "Action", "Timestamp" });

        migrationBuilder.CreateIndex(
            name: "IX_RoleAudit_Action_Timestamp",
            schema: "audits",
            table: "RoleAudit",
            columns: new[] { "Action", "Timestamp" });

        migrationBuilder.CreateIndex(
            name: "IX_ScreenDesignAudit_Action_Timestamp",
            schema: "audits",
            table: "ScreenDesignAudit",
            columns: new[] { "Action", "Timestamp" });

        migrationBuilder.CreateIndex(
            name: "IX_ScreenDesignFileAudit_Action_Timestamp",
            schema: "audits",
            table: "ScreenDesignFileAudit",
            columns: new[] { "Action", "Timestamp" });

        migrationBuilder.CreateIndex(
            name: "IX_ScreenDesignVersionAudit_Action_Timestamp",
            schema: "audits",
            table: "ScreenDesignVersionAudit",
            columns: new[] { "Action", "Timestamp" });

        migrationBuilder.CreateIndex(
            name: "IX_ScreenLanguageAudit_Action_Timestamp",
            schema: "audits",
            table: "ScreenLanguageAudit",
            columns: new[] { "Action", "Timestamp" });

        migrationBuilder.CreateIndex(
            name: "IX_ScreenTranslationAudit_Action_Timestamp",
            schema: "audits",
            table: "ScreenTranslationAudit",
            columns: new[] { "Action", "Timestamp" });

        migrationBuilder.CreateIndex(
            name: "IX_SignageImageAudit_Action_Timestamp",
            schema: "audits",
            table: "SignageImageAudit",
            columns: new[] { "Action", "Timestamp" });

        migrationBuilder.CreateIndex(
            name: "IX_StatusMappingAudit_Action_Timestamp",
            schema: "audits",
            table: "StatusMappingAudit",
            columns: new[] { "Action", "Timestamp" });

        migrationBuilder.CreateIndex(
            name: "IX_UserAudit_Action_Timestamp",
            schema: "audits",
            table: "UserAudit",
            columns: new[] { "Action", "Timestamp" });

        migrationBuilder.CreateIndex(
            name: "IX_UserRoleAudit_Action_Timestamp",
            schema: "audits",
            table: "UserRoleAudit",
            columns: new[] { "Action", "Timestamp" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AeroConfigurationAudit",
            schema: "audits");

        migrationBuilder.DropTable(
            name: "AirlineLogoAudit",
            schema: "audits");

        migrationBuilder.DropTable(
            name: "AirlineLogoTextAudit",
            schema: "audits");

        migrationBuilder.DropTable(
            name: "DisplayClientAudit",
            schema: "audits");

        migrationBuilder.DropTable(
            name: "DisplayClientGroupAudit",
            schema: "audits");

        migrationBuilder.DropTable(
            name: "FidsSettingAudit",
            schema: "audits");

        migrationBuilder.DropTable(
            name: "FieldMappingAudit",
            schema: "audits");

        migrationBuilder.DropTable(
            name: "FlightTypeMappingAudit",
            schema: "audits");

        migrationBuilder.DropTable(
            name: "PermissionAudit",
            schema: "audits");

        migrationBuilder.DropTable(
            name: "RoleAudit",
            schema: "audits");

        migrationBuilder.DropTable(
            name: "ScreenDesignAudit",
            schema: "audits");

        migrationBuilder.DropTable(
            name: "ScreenDesignFileAudit",
            schema: "audits");

        migrationBuilder.DropTable(
            name: "ScreenDesignVersionAudit",
            schema: "audits");

        migrationBuilder.DropTable(
            name: "ScreenLanguageAudit",
            schema: "audits");

        migrationBuilder.DropTable(
            name: "ScreenTranslationAudit",
            schema: "audits");

        migrationBuilder.DropTable(
            name: "SignageImageAudit",
            schema: "audits");

        migrationBuilder.DropTable(
            name: "StatusMappingAudit",
            schema: "audits");

        migrationBuilder.DropTable(
            name: "UserAudit",
            schema: "audits");

        migrationBuilder.DropTable(
            name: "UserRoleAudit",
            schema: "audits");
    }
}
