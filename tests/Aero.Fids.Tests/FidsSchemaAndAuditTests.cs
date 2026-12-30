using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Aero.Fids.Domain.AirlineLogos;
using Aero.Fids.Domain.Audit;
using Aero.Fids.Domain.Boards;
using Aero.Fids.Domain.Flights;
using Aero.Fids.Domain.ScreenDesigns;
using Aero.Fids.Domain.Settings;
using Aero.Fids.Domain.Signages;
using Aero.Fids.Infrastructure.Persistence;
using Aero.Fids.Web;
using Aero.Shared.Domain;
using Aero.Shared.Domain.Identity;
using Aero.Shared.Domain.Identity.Audits;
using Aero.Shared.Infrastructure.Interceptors;
using Aero.Shared.Infrastructure.Persistence;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.PostgreSql;

namespace Aero.Fids.Tests;

/// <summary>The schema of every FIDS table, and the history rows the AuditInterceptor writes for the FIDS entities.</summary>
public class FidsSchemaAndAuditTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly Dictionary<string, string> _expectedSchemas = new()
    {
        ["User"] = "identity",
        ["Role"] = "identity",
        ["UserRole"] = "identity",
        ["Permission"] = "identity",
        ["RolePermission"] = "identity",
        ["DisplayClientGroup"] = "metadata",
        ["DisplayClient"] = "metadata",
        ["ScreenDesign"] = "metadata",
        ["ScreenDesignVersion"] = "metadata",
        ["ScreenDesignFile"] = "metadata",
        ["FieldMapping"] = "metadata",
        ["StatusMapping"] = "metadata",
        ["FlightTypeMapping"] = "metadata",
        ["SignageImage"] = "metadata",
        ["AirlineLogo"] = "metadata",
        ["AirlineLogoText"] = "metadata",
        ["ScreenLanguage"] = "metadata",
        ["ScreenTranslation"] = "metadata",
        ["FidsSetting"] = "ops",
        ["AeroConfiguration"] = "ops",
        ["RefreshTokenSet"] = "public",
        ["UserAudit"] = "audits",
        ["RoleAudit"] = "audits",
        ["UserRoleAudit"] = "audits",
        ["PermissionAudit"] = "audits",
        ["AeroConfigurationAudit"] = "audits",
        ["DisplayClientGroupAudit"] = "audits",
        ["DisplayClientAudit"] = "audits",
        ["ScreenDesignAudit"] = "audits",
        ["ScreenDesignVersionAudit"] = "audits",
        ["ScreenDesignFileAudit"] = "audits",
        ["FieldMappingAudit"] = "audits",
        ["StatusMappingAudit"] = "audits",
        ["FlightTypeMappingAudit"] = "audits",
        ["SignageImageAudit"] = "audits",
        ["AirlineLogoAudit"] = "audits",
        ["AirlineLogoTextAudit"] = "audits",
        ["ScreenLanguageAudit"] = "audits",
        ["ScreenTranslationAudit"] = "audits",
        ["FidsSettingAudit"] = "audits",
    };

    [Fact(DisplayName = "Every FIDS table of the model is in its schema, and only RefreshTokenSet is in public")]
    public void Model_tables_are_in_their_schemas()
    {
        using var db = new FidsDbContext(new DbContextOptionsBuilder<FidsDbContext>().UseNpgsql("Host=none;Database=none").Options);
        var actual = db.Model.GetEntityTypes()
            .Select(t => (Name: t.GetTableName()!, Schema: t.GetSchema() ?? "public"))
            .ToDictionary(t => t.Name, t => t.Schema);

        Assert.Equal(_expectedSchemas.OrderBy(p => p.Key), actual.OrderBy(p => p.Key));
        Assert.Equal(["RefreshTokenSet"], actual.Where(p => p.Value == "public").Select(p => p.Key));
    }

    [Fact(DisplayName = "On a real database the migrations create exactly these tables, leave no pending model change, and the audit interceptor writes jsonb rows")]
    public async Task Migrated_database_matches_the_model()
    {
        await using var container = await StartAsync();
        await using var db = CreateMigrationContext(container);
        await db.Database.MigrateAsync(Ct);

        Assert.False(db.Database.HasPendingModelChanges());

        var tables = new Dictionary<string, string>();
        await using (var cmd = db.Database.GetDbConnection().CreateCommand())
        {
            await db.Database.OpenConnectionAsync(Ct);
            cmd.CommandText = "SELECT table_name, table_schema FROM information_schema.tables WHERE table_schema NOT IN ('pg_catalog','information_schema') AND table_type='BASE TABLE'";
            await using var reader = await cmd.ExecuteReaderAsync(Ct);
            while (await reader.ReadAsync(Ct))
                tables[reader.GetString(0)] = reader.GetString(1);
        }
        tables.Remove("MigrationHistory");
        Assert.Equal(_expectedSchemas.OrderBy(p => p.Key), tables.OrderBy(p => p.Key));

        // A real insert through the context with the interceptor: the history row is in audits.
        await using var audited = FidsDbContextFactory.Create(container.GetConnectionString());
        audited.Set<FidsSetting>().Add(FidsSetting.Create("Display.Test", "1"));
        using (AuditUser.Use("circuit-user"))
            await audited.SaveChangesAsync(Ct);
        var row = await audited.Set<FidsSettingAudit>().AsNoTracking().SingleAsync(Ct);
        Assert.Equal(("Added", "circuit-user"), (row.Action, row.CreatedBy));
        Assert.Equal("Display.Test", JsonDocument.Parse(row.PrimaryKey).RootElement.GetProperty("Key").GetString());
    }

    [Fact(DisplayName = "Rows of a database made before the schema moves survive the migrations, and identity numbers go on")]
    public async Task Existing_rows_survive_the_schema_moves()
    {
        await using var container = await StartAsync();
        await using var db = CreateMigrationContext(container);
        var migrator = db.GetService<IMigrator>();

        await migrator.MigrateAsync("20261229120922_AirlineLogoPurpose", Ct);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO \"FidsSetting\" (\"Key\", \"Value\") VALUES ('A', '1'); " +
            "INSERT INTO \"ScreenLanguage\" (\"Code\", \"Name\", \"IsRightToLeft\") VALUES ('en', 'English', false); " +
            "INSERT INTO \"PermissionSet\" (\"Code\") VALUES ('p.read'); " +
            "INSERT INTO \"DisplayClientGroup\" (\"Name\", \"SortOrder\", \"CreatedAt\") VALUES ('Root', 0, now()); " +
            "INSERT INTO \"DisplayClientGroup\" (\"Name\", \"SortOrder\", \"CreatedAt\") VALUES ('Second', 0, now());", Ct);

        await migrator.MigrateAsync(null, Ct);

        Assert.Equal(["A"], await db.Set<FidsSetting>().AsNoTracking().Select(s => s.Key).ToListAsync(Ct));
        Assert.Equal(["en"], await db.Set<ScreenLanguage>().AsNoTracking().Select(s => s.Code).ToListAsync(Ct));
        Assert.Equal(["p.read"], await db.Set<Permission>().AsNoTracking().Select(s => s.Code).ToListAsync(Ct));
        db.Set<DisplayClientGroup>().Add(DisplayClientGroup.Create("Third", 1, 0, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync(Ct);
        // The DisplayClientGroups migration made the root (1); the two rows above are 2 and 3.
        Assert.Equal(4, await db.Set<DisplayClientGroup>().MaxAsync(g => g.Id, Ct));

        // Down moves every table back to public and keeps the rows.
        await db.Database.CloseConnectionAsync();
        await migrator.MigrateAsync("20261229120922_AirlineLogoPurpose", Ct);
        Assert.Equal(1, await CountAsync(db, "SELECT count(*) FROM public.\"FidsSetting\""));
        Assert.Equal(1, await CountAsync(db, "SELECT count(*) FROM public.\"PermissionSet\""));
        Assert.Equal(0, await CountAsync(db, "SELECT count(*) FROM information_schema.tables WHERE table_schema IN ('identity', 'metadata', 'ops', 'audits') AND table_type = 'BASE TABLE'"));
    }

    // ---- audit rows ----

    private sealed class Db : IAsyncDisposable
    {
        public Db(string? requestUser = null)
        {
            var accessor = new HttpContextAccessor();
            if (requestUser is not null)
                accessor.HttpContext = new DefaultHttpContext { User = Principal(requestUser) };
            Context = new FidsDbContext(new DbContextOptionsBuilder<FidsDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .AddInterceptors(new AuditInterceptor(accessor, TimeProvider.System)).Options);
        }

        public FidsDbContext Context { get; }

        public async ValueTask DisposeAsync()
        {
            new HttpContextAccessor().HttpContext = null;
            await Context.DisposeAsync();
        }

        public Task<List<T>> Rows<T>() where T : AuditLogBase => Context.Set<T>().AsNoTracking().OrderBy(a => a.Id).ToListAsync(Ct);
    }

    private static ClaimsPrincipal Principal(string name) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.Name, name)], "test"));

    private static JsonElement Snap(AuditLogBase row) => JsonDocument.Parse(row.Snapshot).RootElement;

    private static async Task<AuditLogBase> Single<T>(Db db, string action) where T : AuditLogBase
    {
        var rows = (await db.Rows<T>()).Where(r => r.Action == action).ToList();
        return Assert.Single(rows);
    }

    private static readonly byte[] _imageBytes = Encoding.UTF8.GetBytes("IMAGE-BYTES-MARKER-0123456789");
    private static readonly byte[] _fileBytes = Encoding.UTF8.GetBytes("FILE-CONTENT-MARKER-0123456789");

    [Fact(DisplayName = "Identity: add, change and delete of user, role, user role and permission write one row each; the password hash is not in the history")]
    public async Task Identity_changes_are_audited()
    {
        await using var db = new Db("admin");
        var ctx = db.Context;

        var role = Role.Create("Operator", "Runs the screens");
        var user = User.Create("jane", "HASH-SECRET-1", "Jane");
        ctx.Set<Role>().Add(role);
        ctx.Set<User>().Add(user);
        ctx.Set<Permission>().Add(Permission.Create("screens.read", "Read screens"));
        ctx.Set<RolePermission>().Add(RolePermission.Create("Operator", "screens.read"));
        await ctx.SaveChangesAsync(Ct);
        user.AssignRole("Operator");
        await ctx.SaveChangesAsync(Ct);

        var added = await Single<UserAudit>(db, "Added");
        Assert.Equal("admin", added.CreatedBy);
        Assert.Equal(user.Id, JsonDocument.Parse(added.PrimaryKey).RootElement.GetProperty("Id").GetInt32());
        Assert.Equal("jane", Snap(added).GetProperty("Username").GetString());
        Assert.Equal("Operator", JsonDocument.Parse((await Single<RoleAudit>(db, "Added")).PrimaryKey).RootElement.GetProperty("Id").GetString());
        Assert.Equal("screens.read", JsonDocument.Parse((await Single<PermissionAudit>(db, "Added")).PrimaryKey).RootElement.GetProperty("Code").GetString());
        var userRole = JsonDocument.Parse((await Single<UserRoleAudit>(db, "Added")).PrimaryKey).RootElement;
        Assert.Equal(("Operator", user.Id), (userRole.GetProperty("RoleName").GetString(), userRole.GetProperty("UserId").GetInt32()));
        // RolePermission is not audited, as in Flight.
        Assert.DoesNotContain(ctx.Model.GetEntityTypes(), t => t.ClrType.Name == "RolePermissionAudit");

        user.UpdateProfile("Jane Doe");
        user.ChangePasswordHash("HASH-SECRET-2");
        await ctx.SaveChangesAsync(Ct);
        var modified = await Single<UserAudit>(db, "Modified");
        Assert.Equal("Jane Doe", Snap(modified).GetProperty("Real Name").GetProperty("new").GetString());
        Assert.False(Snap(modified).TryGetProperty("Password Hash", out _));

        user.RemoveRole("Operator");
        await ctx.SaveChangesAsync(Ct);
        await Single<UserRoleAudit>(db, "Deleted");
        ctx.Set<User>().Remove(user);
        await ctx.SaveChangesAsync(Ct);
        await Single<UserAudit>(db, "Deleted");

        var everything = string.Concat((await db.Rows<UserAudit>()).Select(r => r.Snapshot));
        Assert.DoesNotContain("HASH-SECRET", everything);
        Assert.DoesNotContain("Password Hash", everything);
    }

    [Fact(DisplayName = "Metadata: all 13 tables write an Added row, a Modified row where changed and a Deleted row; image bytes and file contents are not in the history")]
    public async Task Metadata_changes_are_audited_without_heavy_bytes()
    {
        await using var db = new Db("designer");
        var ctx = db.Context;
        var now = DateTimeOffset.UtcNow;

        var group = DisplayClientGroup.Create("Root", 0, 0, now);
        var client = DisplayClient.Create("Hall", "DepartureFlightList", null, null, 1, 0, now);
        var design = ScreenDesign.Create("Board", "DepartureFlightList", null, now);
        design.AddVersion("index.html", null, [ScreenDesignFile.Create("index.html", "text/html", _fileBytes, "file-hash-1")], now);
        var logo = AirlineLogo.CreateImage("KL", "gate", "", "image/png", _imageBytes, 10, 20, "logo-checksum-1", now, "uploader-1");
        var textLogo = AirlineLogo.CreateText("AF", "gate", "", "Air France", new Dictionary<string, string> { ["en"] = "Air France" }, now, "uploader-2");
        ctx.AddRange(
            group, client, design, logo, textLogo,
            FieldMapping.Create("Gate", null, "gate"), StatusMapping.Create("Flight", null, "LND", "Landed"),
            FlightTypeMapping.Create("J", "Scheduled", "P", true),
            SignageImage.Create("Welcome", _imageBytes, "image/png", null, null, 1),
            ScreenLanguage.Create("en", "English", false), ScreenTranslation.Create("en", "GATE", "Gate"));
        await ctx.SaveChangesAsync(Ct);

        await Single<DisplayClientGroupAudit>(db, "Added");
        await Single<DisplayClientAudit>(db, "Added");
        await Single<ScreenDesignAudit>(db, "Added");
        await Single<ScreenDesignVersionAudit>(db, "Added");
        var file = await Single<ScreenDesignFileAudit>(db, "Added");
        await Single<FieldMappingAudit>(db, "Added");
        await Single<StatusMappingAudit>(db, "Added");
        await Single<FlightTypeMappingAudit>(db, "Added");
        await Single<SignageImageAudit>(db, "Added");
        Assert.Equal(2, (await db.Rows<AirlineLogoAudit>()).Count);
        await Single<AirlineLogoTextAudit>(db, "Added");
        await Single<ScreenLanguageAudit>(db, "Added");
        var translation = await Single<ScreenTranslationAudit>(db, "Added");
        Assert.All(await db.Rows<DisplayClientAudit>(), r => Assert.Equal("designer", r.CreatedBy));

        // What stays of a file and a logo: path, type, hash, size, width, height, uploader.
        Assert.Equal(("index.html", "text/html", "file-hash-1"),
            (Snap(file).GetProperty("Path").GetString(), Snap(file).GetProperty("Content Type").GetString(), Snap(file).GetProperty("Hash").GetString()));
        var logoRow = (await db.Rows<AirlineLogoAudit>()).First(r => Snap(r).GetProperty("Airline Code").GetString() == "KL");
        Assert.Equal(("logo-checksum-1", 10, 20, "uploader-1"),
            (Snap(logoRow).GetProperty("Checksum").GetString(), Snap(logoRow).GetProperty("Width").GetInt32(),
             Snap(logoRow).GetProperty("Height").GetInt32(), Snap(logoRow).GetProperty("Uploaded By").GetString()));
        Assert.Equal("GATE", JsonDocument.Parse(translation.PrimaryKey).RootElement.GetProperty("Key").GetString());

        client.Update("Hall 2", "DepartureFlightList", null, null, 1, true, now);
        ctx.Set<ScreenLanguage>().Single().Update("English (UK)", false);
        await ctx.SaveChangesAsync(Ct);
        Assert.Equal(("Hall", "Hall 2"), (Snap(await Single<DisplayClientAudit>(db, "Modified")).GetProperty("Name").GetProperty("old").GetString(),
            Snap(await Single<DisplayClientAudit>(db, "Modified")).GetProperty("Name").GetProperty("new").GetString()));
        await Single<ScreenLanguageAudit>(db, "Modified");

        ctx.RemoveRange(client, ctx.Set<SignageImage>().Single(), ctx.Set<FieldMapping>().Single(), ctx.Set<ScreenTranslation>().Single(),
            ctx.Set<ScreenLanguage>().Single(), ctx.Set<StatusMapping>().Single(), ctx.Set<FlightTypeMapping>().Single());
        ctx.Remove(await ctx.Set<ScreenDesign>().Include(d => d.Versions).ThenInclude(v => v.Files).SingleAsync(Ct));
        ctx.Remove(await ctx.Set<AirlineLogo>().Include(l => l.Texts).SingleAsync(l => l.AirlineCode == "AF", Ct));
        ctx.Remove(group);
        await ctx.SaveChangesAsync(Ct);
        await Single<DisplayClientGroupAudit>(db, "Deleted");
        await Single<DisplayClientAudit>(db, "Deleted");
        await Single<ScreenDesignAudit>(db, "Deleted");
        await Single<ScreenDesignVersionAudit>(db, "Deleted");
        await Single<ScreenDesignFileAudit>(db, "Deleted");
        await Single<FieldMappingAudit>(db, "Deleted");
        await Single<StatusMappingAudit>(db, "Deleted");
        await Single<FlightTypeMappingAudit>(db, "Deleted");
        await Single<SignageImageAudit>(db, "Deleted");
        await Single<AirlineLogoTextAudit>(db, "Deleted");
        await Single<ScreenTranslationAudit>(db, "Deleted");
        await Single<ScreenLanguageAudit>(db, "Deleted");

        var everything = string.Concat(
            (await db.Rows<ScreenDesignFileAudit>()).Select(r => r.Snapshot)
            .Concat((await db.Rows<SignageImageAudit>()).Select(r => r.Snapshot))
            .Concat((await db.Rows<AirlineLogoAudit>()).Select(r => r.Snapshot)));
        Assert.DoesNotContain(Convert.ToBase64String(_imageBytes), everything);
        Assert.DoesNotContain(Convert.ToBase64String(_fileBytes), everything);
        Assert.DoesNotContain("Image Data", everything);
        Assert.DoesNotContain("\"Content\"", everything);
    }

    [Fact(DisplayName = "Ops: FidsSetting and AeroConfiguration are audited; the seeded-texts marker keeps its row but shows ***")]
    public async Task Ops_changes_are_audited_and_the_marker_is_redacted()
    {
        await using var db = new Db("admin");
        var ctx = db.Context;

        var marker = FidsSetting.Create(FidsSettingKeys.SeededTexts, "[\"en\",\"en/GATE\"]");
        var plain = FidsSetting.Create("Display.Language", "en");
        var config = AeroConfiguration.Create("Site", "A", "string");
        ctx.AddRange(marker, plain, config);
        await ctx.SaveChangesAsync(Ct);
        marker.UpdateValue("[\"en\"]");
        plain.UpdateValue("tr");
        config.UpdateValue("B");
        await ctx.SaveChangesAsync(Ct);

        var settings = await db.Rows<FidsSettingAudit>();
        var markerAdded = settings.Single(r => r.Action == "Added" && r.PrimaryKey.Contains("SeededTexts"));
        Assert.Equal("***", Snap(markerAdded).GetProperty("Value").GetString());
        Assert.DoesNotContain("en/GATE", string.Concat(settings.Select(r => r.Snapshot)));
        Assert.Equal("en", Snap(settings.Single(r => r.Action == "Added" && r.PrimaryKey.Contains("Display.Language"))).GetProperty("Value").GetString());
        var configRows = await db.Rows<AeroConfigurationAudit>();
        Assert.Equal(["Added", "Modified"], configRows.Select(r => r.Action));
        Assert.Equal("B", Snap(configRows[1]).GetProperty("Value").GetProperty("new").GetString());

        ctx.Remove(plain);
        await ctx.SaveChangesAsync(Ct);
        await Single<FidsSettingAudit>(db, "Deleted");
    }

    [Fact(DisplayName = "A background save (no request, no circuit) is audited as system")]
    public async Task Background_work_is_audited_as_system()
    {
        await using var db = new Db();
        db.Context.Add(FidsSetting.Create("K", "V"));
        await db.Context.SaveChangesAsync(Ct);
        Assert.Equal("system", (await Single<FidsSettingAudit>(db, "Added")).CreatedBy);
    }

    [Fact(DisplayName = "Inside a circuit the audit user is the signed-in user of the circuit, also without an HTTP request")]
    public async Task Circuit_calls_are_audited_with_the_signed_in_user()
    {
        await using var db = new Db();
        var handler = new FidsTenantCircuitHandler(new FixedAuthentication(Principal("maria")), null!, null!, NullLogger<FidsTenantCircuitHandler>.Instance);

        // Two calls of the same circuit, one after the other, each in its own async flow as Blazor runs them.
        await handler.CreateInboundActivityHandler(async _ =>
        {
            await Task.Yield();
            db.Context.Add(FidsSetting.Create("K1", "V"));
            await db.Context.SaveChangesAsync(Ct);
        })(null!);
        // After the call the user does not stay behind.
        db.Context.Add(FidsSetting.Create("K2", "V"));
        await db.Context.SaveChangesAsync(Ct);

        var rows = await db.Rows<FidsSettingAudit>();
        Assert.Equal(["maria", "system"], rows.Select(r => r.CreatedBy));
        handler.Dispose();
    }

    [Fact(DisplayName = "An HTTP request's user is audited, and the circuit user wins inside a circuit call")]
    public async Task Request_user_is_audited()
    {
        await using var db = new Db("api-user");
        db.Context.Add(FidsSetting.Create("K", "V"));
        await db.Context.SaveChangesAsync(Ct);
        Assert.Equal("api-user", (await Single<FidsSettingAudit>(db, "Added")).CreatedBy);

        using (AuditUser.Use("circuit-user"))
        {
            db.Context.Add(FidsSetting.Create("K2", "V"));
            await db.Context.SaveChangesAsync(Ct);
        }
        Assert.Equal(["api-user", "circuit-user"], (await db.Rows<FidsSettingAudit>()).Select(r => r.CreatedBy));
    }

    [Fact(DisplayName = "The CreatedBy of shared entities (users) names the circuit user too")]
    public async Task Shared_entity_stamps_name_the_circuit_user()
    {
        await using var db = new Db();
        using (AuditUser.Use("maria"))
        {
            db.Context.Add(User.Create("kim", "HASH"));
            await db.Context.SaveChangesAsync(Ct);
        }
        Assert.Equal("maria", db.Context.Set<User>().AsNoTracking().Single().CreatedBy);
    }

    private sealed class FixedAuthentication(ClaimsPrincipal user) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(user));
    }

    private static async Task<long> CountAsync(FidsDbContext db, string sql)
    {
        await db.Database.OpenConnectionAsync(Ct);
        await using var cmd = db.Database.GetDbConnection().CreateCommand();
        cmd.CommandText = sql;
        return (long)(await cmd.ExecuteScalarAsync(Ct))!;
    }

    private static FidsDbContext CreateMigrationContext(PostgreSqlContainer container) =>
        new(new DbContextOptionsBuilder<FidsDbContext>()
            .UseNpgsql(container.GetConnectionString(), npgsql => npgsql.MigrationsAssembly("Aero.Fids.Migrations").MigrationsHistoryTable("MigrationHistory")).Options);

    private static async Task<PostgreSqlContainer> StartAsync()
    {
        try
        {
            Environment.SetEnvironmentVariable("TESTCONTAINERS_RYUK_DISABLED", "true");
            var container = new PostgreSqlBuilder("postgres:17-alpine").Build();
            await container.StartAsync(Ct);
            return container;
        }
        catch (Exception ex)
        {
            Assert.Skip("PostgreSQL container could not be started (is Docker running?): " + ex.Message);
            throw;
        }
    }
}
