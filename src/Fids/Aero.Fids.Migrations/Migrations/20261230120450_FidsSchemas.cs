using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aero.Fids.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261230120450_FidsSchemas : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropPrimaryKey(
            name: "PK_RolePermissionSet",
            table: "RolePermissionSet");

        migrationBuilder.DropPrimaryKey(
            name: "PK_PermissionSet",
            table: "PermissionSet");

        migrationBuilder.DropPrimaryKey(
            name: "PK_AeroConfigurationSet",
            table: "AeroConfigurationSet");

        migrationBuilder.EnsureSchema(
            name: "ops");

        migrationBuilder.EnsureSchema(
            name: "metadata");

        migrationBuilder.EnsureSchema(
            name: "identity");

        migrationBuilder.RenameTable(
            name: "UserRole",
            newName: "UserRole",
            newSchema: "identity");

        migrationBuilder.RenameTable(
            name: "User",
            newName: "User",
            newSchema: "identity");

        migrationBuilder.RenameTable(
            name: "StatusMapping",
            newName: "StatusMapping",
            newSchema: "metadata");

        migrationBuilder.RenameTable(
            name: "SignageImage",
            newName: "SignageImage",
            newSchema: "metadata");

        migrationBuilder.RenameTable(
            name: "ScreenTranslation",
            newName: "ScreenTranslation",
            newSchema: "metadata");

        migrationBuilder.RenameTable(
            name: "ScreenLanguage",
            newName: "ScreenLanguage",
            newSchema: "metadata");

        migrationBuilder.RenameTable(
            name: "ScreenDesignVersion",
            newName: "ScreenDesignVersion",
            newSchema: "metadata");

        migrationBuilder.RenameTable(
            name: "ScreenDesignFile",
            newName: "ScreenDesignFile",
            newSchema: "metadata");

        migrationBuilder.RenameTable(
            name: "ScreenDesign",
            newName: "ScreenDesign",
            newSchema: "metadata");

        migrationBuilder.RenameTable(
            name: "Role",
            newName: "Role",
            newSchema: "identity");

        migrationBuilder.RenameTable(
            name: "FlightTypeMapping",
            newName: "FlightTypeMapping",
            newSchema: "metadata");

        migrationBuilder.RenameTable(
            name: "FieldMapping",
            newName: "FieldMapping",
            newSchema: "metadata");

        migrationBuilder.RenameTable(
            name: "FidsSetting",
            newName: "FidsSetting",
            newSchema: "ops");

        migrationBuilder.RenameTable(
            name: "DisplayClientGroup",
            newName: "DisplayClientGroup",
            newSchema: "metadata");

        migrationBuilder.RenameTable(
            name: "DisplayClient",
            newName: "DisplayClient",
            newSchema: "metadata");

        migrationBuilder.RenameTable(
            name: "AirlineLogoText",
            newName: "AirlineLogoText",
            newSchema: "metadata");

        migrationBuilder.RenameTable(
            name: "AirlineLogo",
            newName: "AirlineLogo",
            newSchema: "metadata");

        migrationBuilder.RenameTable(
            name: "RolePermissionSet",
            newName: "RolePermission",
            newSchema: "identity");

        migrationBuilder.RenameTable(
            name: "PermissionSet",
            newName: "Permission",
            newSchema: "identity");

        migrationBuilder.RenameTable(
            name: "AeroConfigurationSet",
            newName: "AeroConfiguration",
            newSchema: "ops");

        migrationBuilder.AddPrimaryKey(
            name: "PK_RolePermission",
            schema: "identity",
            table: "RolePermission",
            columns: new[] { "RoleName", "PermissionCode" });

        migrationBuilder.AddPrimaryKey(
            name: "PK_Permission",
            schema: "identity",
            table: "Permission",
            column: "Code");

        migrationBuilder.AddPrimaryKey(
            name: "PK_AeroConfiguration",
            schema: "ops",
            table: "AeroConfiguration",
            column: "Id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropPrimaryKey(
            name: "PK_RolePermission",
            schema: "identity",
            table: "RolePermission");

        migrationBuilder.DropPrimaryKey(
            name: "PK_Permission",
            schema: "identity",
            table: "Permission");

        migrationBuilder.DropPrimaryKey(
            name: "PK_AeroConfiguration",
            schema: "ops",
            table: "AeroConfiguration");

        migrationBuilder.RenameTable(
            name: "UserRole",
            schema: "identity",
            newName: "UserRole",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "User",
            schema: "identity",
            newName: "User",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "StatusMapping",
            schema: "metadata",
            newName: "StatusMapping",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "SignageImage",
            schema: "metadata",
            newName: "SignageImage",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "ScreenTranslation",
            schema: "metadata",
            newName: "ScreenTranslation",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "ScreenLanguage",
            schema: "metadata",
            newName: "ScreenLanguage",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "ScreenDesignVersion",
            schema: "metadata",
            newName: "ScreenDesignVersion",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "ScreenDesignFile",
            schema: "metadata",
            newName: "ScreenDesignFile",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "ScreenDesign",
            schema: "metadata",
            newName: "ScreenDesign",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "Role",
            schema: "identity",
            newName: "Role",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "FlightTypeMapping",
            schema: "metadata",
            newName: "FlightTypeMapping",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "FieldMapping",
            schema: "metadata",
            newName: "FieldMapping",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "FidsSetting",
            schema: "ops",
            newName: "FidsSetting",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "DisplayClientGroup",
            schema: "metadata",
            newName: "DisplayClientGroup",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "DisplayClient",
            schema: "metadata",
            newName: "DisplayClient",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "AirlineLogoText",
            schema: "metadata",
            newName: "AirlineLogoText",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "AirlineLogo",
            schema: "metadata",
            newName: "AirlineLogo",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "RolePermission",
            schema: "identity",
            newName: "RolePermissionSet",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "Permission",
            schema: "identity",
            newName: "PermissionSet",
            newSchema: "public");

        migrationBuilder.RenameTable(
            name: "AeroConfiguration",
            schema: "ops",
            newName: "AeroConfigurationSet",
            newSchema: "public");

        migrationBuilder.AddPrimaryKey(
            name: "PK_RolePermissionSet",
            table: "RolePermissionSet",
            columns: new[] { "RoleName", "PermissionCode" });

        migrationBuilder.AddPrimaryKey(
            name: "PK_PermissionSet",
            table: "PermissionSet",
            column: "Code");

        migrationBuilder.AddPrimaryKey(
            name: "PK_AeroConfigurationSet",
            table: "AeroConfigurationSet",
            column: "Id");
    }
}
