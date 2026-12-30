using System.Reflection;
using Aero.Fids.Application.Audit;
using Aero.Fids.Domain;
using Aero.Fids.Domain.Boards;
using Aero.Fids.Domain.Identities;
using Aero.Fids.Domain.Settings;
using Aero.Fids.Infrastructure.Persistence;
using Aero.Fids.Web.Pages.Admin;
using Aero.Shared.Domain.Identity;
using Aero.Shared.Infrastructure.Extensions;
using Aero.Shared.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Aero.Fids.Tests;

/// <summary>
/// The audit log service on a real PostgreSQL database: the rows are written by the app's own context and the
/// AuditInterceptor, so what is read is what the app really writes.
/// </summary>
public sealed class AuditLogServiceTests(AuditLogServiceTests.Postgres postgres) : IClassFixture<AuditLogServiceTests.Postgres>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string _istanbul = "Europe/Istanbul"; // UTC+3 all year

    public sealed class Postgres : IAsyncLifetime
    {
        private PostgreSqlContainer? _container;
        private string? _skip;

        public async ValueTask InitializeAsync()
        {
            try
            {
                Environment.SetEnvironmentVariable("TESTCONTAINERS_RYUK_DISABLED", "true");
                _container = new PostgreSqlBuilder("postgres:17-alpine").Build();
                await _container.StartAsync(TestContext.Current.CancellationToken);
            }
            catch (Exception ex)
            {
                _skip = "PostgreSQL container could not be started (is Docker running?): " + ex.Message;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_container is not null)
                await _container.DisposeAsync();
        }

        /// <summary>A new migrated database in the container, so the tests do not see each other's rows.</summary>
        public async Task<string> NewDatabaseAsync()
        {
            if (_skip is not null)
                Assert.Skip(_skip);
            var name = "audit_" + Guid.NewGuid().ToString("N");
            await using (var admin = new NpgsqlConnection(_container!.GetConnectionString()))
            {
                await admin.OpenAsync(Ct);
                await using var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", admin);
                await create.ExecuteNonQueryAsync(Ct);
            }
            var connection = new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = name, Pooling = false }.ConnectionString;
            await using var migrate = new FidsDbContext(new DbContextOptionsBuilder<FidsDbContext>()
                .UseNpgsql(connection, npgsql => npgsql.MigrationsAssembly("Aero.Fids.Migrations").MigrationsHistoryTable("MigrationHistory")).Options);
            await migrate.Database.MigrateAsync(Ct);
            return connection;
        }
    }

    // A writer whose clock the test sets, so audit rows get the times the test wants.
    private sealed class World(string connection, FakeClock clock)
    {
        public FakeClock Clock { get; } = clock;

        public async Task SaveAsync(string user, Action<FidsDbContext> change)
        {
            await using var db = FidsDbContextFactory.Create(connection, Clock);
            change(db);
            using (AuditUser.Use(user))
                await db.SaveChangesAsync(Ct);
        }

        public async Task SaveAsync(string user, Func<FidsDbContext, Task> change)
        {
            await using var db = FidsDbContextFactory.Create(connection, Clock);
            await change(db);
            using (AuditUser.Use(user))
                await db.SaveChangesAsync(Ct);
        }

        public async Task<AuditLogPage> SearchAsync(AuditLogQuery query, string zone = "UTC")
        {
            await using var db = FidsDbContextFactory.Create(connection);
            return await new AuditLogService(db).SearchAsync(query, zone, Ct);
        }
    }

    private async Task<World> NewWorldAsync(DateTimeOffset? start = null) =>
        new(await postgres.NewDatabaseAsync(), new FakeClock(start ?? new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero)));

    private static DisplayClient Client(string name, DateTimeOffset now) => DisplayClient.Create(name, "DepartureFlightList", null, null, 1, 1, now);

    // ---- the list of tables ----

    [Fact(DisplayName = "The tables are the 19 audit tables of the model, as the audit registry has them, grouped identity, metadata, ops")]
    public void Tables_come_from_the_model_and_match_the_registry()
    {
        using var db = new FidsDbContext(new DbContextOptionsBuilder<FidsDbContext>().UseNpgsql("Host=none;Database=none").Options);
        var tables = new AuditLogService(db).Tables();

        var registered = db.Model.GetEntityTypes()
            .Select(t => AuditLogTypeRegistry.TryGet(t.ClrType, out var log) ? log!.Name : null)
            .Where(n => n is not null).Order().ToList();
        Assert.Equal(19, tables.Count);
        Assert.Equal(registered, tables.Select(t => t.Name).Order());

        var schemas = tables.Select(t => t.Schema).Distinct().ToList();
        Assert.Equal(["identity", "metadata", "ops"], schemas);
        Assert.Equal(["identity", "identity", "identity", "identity"], tables.Take(4).Select(t => t.Schema));
        Assert.Equal(["ops", "ops"], tables.TakeLast(2).Select(t => t.Schema));
        Assert.Equal("metadata", tables.Single(t => t.Name == "DisplayClientAudit").Schema);
        Assert.Equal("Display client group", tables.Single(t => t.Name == "DisplayClientGroupAudit").DisplayName);
        Assert.Equal("FIDS setting", tables.Single(t => t.Name == "FidsSettingAudit").DisplayName);
        Assert.Equal(["UserId", "RoleName"], tables.Single(t => t.Name == "UserRoleAudit").KeyFields);
    }

    // ---- paging and order ----

    [Fact(DisplayName = "Newest first, with the id breaking ties, paged, with the total, and the page size kept between 1 and 200")]
    public async Task Order_and_paging()
    {
        var w = await NewWorldAsync();
        for (var i = 1; i <= 5; i++)
        {
            await w.SaveAsync("admin", db => db.Add(FidsSetting.Create($"K{i}", "v")));
            w.Clock.Advance(TimeSpan.FromMinutes(1));
        }
        // Three rows of one save share a timestamp.
        await w.SaveAsync("admin", db => db.AddRange(FidsSetting.Create("T1", "v"), FidsSetting.Create("T2", "v"), FidsSetting.Create("T3", "v")));

        var all = await w.SearchAsync(new AuditLogQuery("FidsSettingAudit", PageSize: 200));
        Assert.Equal(8, all.Total);
        Assert.Equal(all.Rows.OrderByDescending(r => r.Timestamp).ThenByDescending(r => r.Id).Select(r => r.Id), all.Rows.Select(r => r.Id));
        Assert.Equal(["T3", "T2", "T1", "K5", "K4", "K3", "K2", "K1"],
            all.Rows.Select(r => r.Values.Single(v => v.Field == "Key").Value));
        Assert.All(all.Rows, r => Assert.Equal(TimeSpan.Zero, r.Timestamp.Offset));

        var page2 = await w.SearchAsync(new AuditLogQuery("FidsSettingAudit", Page: 1, PageSize: 3));
        Assert.Equal((8, 1, 3), (page2.Total, page2.Page, page2.PageSize));
        Assert.Equal(all.Rows.Skip(3).Take(3).Select(r => r.Id), page2.Rows.Select(r => r.Id));
        var last = await w.SearchAsync(new AuditLogQuery("FidsSettingAudit", Page: 2, PageSize: 3));
        Assert.Equal(2, last.Rows.Count);
        Assert.Empty((await w.SearchAsync(new AuditLogQuery("FidsSettingAudit", Page: 9, PageSize: 3))).Rows);

        Assert.Equal(AuditLogQuery.DefaultPageSize, (await w.SearchAsync(new AuditLogQuery("FidsSettingAudit", PageSize: 0))).PageSize);
        Assert.Equal(AuditLogQuery.MaxPageSize, (await w.SearchAsync(new AuditLogQuery("FidsSettingAudit", PageSize: 5000))).PageSize);
        Assert.Equal(0, (await w.SearchAsync(new AuditLogQuery("FidsSettingAudit", Page: -4))).Page);
    }

    // ---- filters ----

    [Fact(DisplayName = "Filters: record key (plain value, JSON, composite needs JSON), user, action; they combine")]
    public async Task Filters()
    {
        var w = await NewWorldAsync();
        var now = w.Clock.GetUtcNow();
        await w.SaveAsync("maria", db => db.AddRange(Client("Hall", now), Client("Gate", now), FidsSetting.Create("Display.Language", "en")));
        w.Clock.Advance(TimeSpan.FromMinutes(5));
        await w.SaveAsync("Kim.Lee", async db =>
        {
            (await db.Set<DisplayClient>().SingleAsync(c => c.Name == "Hall", Ct)).Update("Hall 2", "DepartureFlightList", null, null, 1, true, w.Clock.GetUtcNow());
            (await db.Set<FidsSetting>().SingleAsync(Ct)).UpdateValue("tr");
        });
        w.Clock.Advance(TimeSpan.FromMinutes(5));
        await w.SaveAsync("maria", async db => db.Remove(await db.Set<DisplayClient>().SingleAsync(c => c.Name == "Gate", Ct)));

        // The record key: ids 1 (Hall) and 2 (Gate).
        var hall = await w.SearchAsync(new AuditLogQuery("DisplayClientAudit", RecordKey: "1"));
        Assert.Equal(["Modified", "Added"], hall.Rows.Select(r => r.Action));
        Assert.Equal(2, hall.Total);
        Assert.Equal(["Deleted", "Added"], (await w.SearchAsync(new AuditLogQuery("DisplayClientAudit", RecordKey: " 2 "))).Rows.Select(r => r.Action));
        Assert.Equal(2, (await w.SearchAsync(new AuditLogQuery("DisplayClientAudit", RecordKey: "{ \"Id\": 1 }"))).Total);
        Assert.Equal(0, (await w.SearchAsync(new AuditLogQuery("DisplayClientAudit", RecordKey: "99"))).Total);
        Assert.Equal(2, (await w.SearchAsync(new AuditLogQuery("FidsSettingAudit", RecordKey: "Display.Language"))).Total);
        Assert.Equal(0, (await w.SearchAsync(new AuditLogQuery("FidsSettingAudit", RecordKey: "Display"))).Total);
        await Assert.ThrowsAsync<FidsValidationException>(() => w.SearchAsync(new AuditLogQuery("DisplayClientAudit", RecordKey: "abc")));
        await Assert.ThrowsAsync<FidsValidationException>(() => w.SearchAsync(new AuditLogQuery("DisplayClientAudit", RecordKey: "{oops")));
        await Assert.ThrowsAsync<FidsValidationException>(() => w.SearchAsync(new AuditLogQuery("UserRoleAudit", RecordKey: "1")));

        // The user: part of the name, any case.
        Assert.Equal(3, (await w.SearchAsync(new AuditLogQuery("DisplayClientAudit", User: "maria"))).Total);
        Assert.Equal(1, (await w.SearchAsync(new AuditLogQuery("DisplayClientAudit", User: "KIM"))).Total);
        Assert.Equal(0, (await w.SearchAsync(new AuditLogQuery("DisplayClientAudit", User: "nobody"))).Total);

        // The action, any case; anything else is refused.
        Assert.Equal(2, (await w.SearchAsync(new AuditLogQuery("DisplayClientAudit", Action: "Added"))).Total);
        Assert.Equal(1, (await w.SearchAsync(new AuditLogQuery("DisplayClientAudit", Action: "deleted"))).Total);
        await Assert.ThrowsAsync<FidsValidationException>(() => w.SearchAsync(new AuditLogQuery("DisplayClientAudit", Action: "Updated")));

        // Together.
        var both = await w.SearchAsync(new AuditLogQuery("DisplayClientAudit", RecordKey: "2", User: "maria", Action: "Deleted"));
        Assert.Equal(1, both.Total);
        Assert.Equal(0, (await w.SearchAsync(new AuditLogQuery("DisplayClientAudit", RecordKey: "2", User: "kim"))).Total);

        // A composite key is found by its JSON.
        await w.SaveAsync("maria", db =>
        {
            db.Add(Role.Create("Operator", "Runs the screens"));
            db.Add(User.Create("jane", "HASH", "Jane"));
        });
        await w.SaveAsync("maria", async db => (await db.Set<User>().SingleAsync(Ct)).AssignRole("Operator"));
        var userRole = await w.SearchAsync(new AuditLogQuery("UserRoleAudit", RecordKey: "{\"RoleName\":\"Operator\",\"UserId\":1}"));
        Assert.Equal(1, userRole.Total);
    }

    [Fact(DisplayName = "Dates are days at the airport: the start of the day is included, the end is the start of the next day, both in the airport's zone")]
    public async Task Dates_are_airport_days()
    {
        // Istanbul is UTC+3: its 2026-12-02 runs from 2026-12-01 21:00Z to 2026-12-02 21:00Z.
        var w = await NewWorldAsync(new DateTimeOffset(2026, 12, 1, 20, 59, 59, TimeSpan.Zero));
        await w.SaveAsync("a", db => db.Add(FidsSetting.Create("before", "v")));          // 12-01 23:59:59 local
        w.Clock.Advance(TimeSpan.FromSeconds(1));
        await w.SaveAsync("a", db => db.Add(FidsSetting.Create("first", "v")));           // 12-02 00:00:00 local
        w.Clock.Advance(TimeSpan.FromHours(24) - TimeSpan.FromSeconds(1));
        await w.SaveAsync("a", db => db.Add(FidsSetting.Create("last", "v")));            // 12-02 23:59:59 local, 20:59:59Z
        w.Clock.Advance(TimeSpan.FromSeconds(1));
        await w.SaveAsync("a", db => db.Add(FidsSetting.Create("after", "v")));           // 12-03 00:00:00 local, 21:00Z

        async Task<string[]> Keys(DateOnly? from, DateOnly? to, string zone) =>
            [.. (await w.SearchAsync(new AuditLogQuery("FidsSettingAudit", From: from, To: to), zone)).Rows
                .Select(r => r.Values.Single(v => v.Field == "Key").Value!).Order()];

        var day = new DateOnly(2026, 12, 2);
        Assert.Equal(["first", "last"], await Keys(day, day, _istanbul));
        // The same day typed in UTC is another window: 12-02 00:00Z to 12-03 00:00Z.
        Assert.Equal(["after", "last"], await Keys(day, day, "UTC"));
        Assert.Equal(["after", "first", "last"], await Keys(day, null, _istanbul));
        Assert.Equal(["before", "first", "last"], await Keys(null, day, _istanbul));
        Assert.Equal(["before"], await Keys(null, day.AddDays(-1), _istanbul));
        Assert.Equal(4, (await Keys(null, null, _istanbul)).Length);
        // An unknown zone is UTC.
        Assert.Equal(["after", "last"], await Keys(day, day, "No/Such_Zone"));

        // The rows carry the instant; showing it at the airport is the page's TenantLocalTime.
        var row = (await w.SearchAsync(new AuditLogQuery("FidsSettingAudit", RecordKey: "first"))).Rows.Single();
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 21, 0, 0, TimeSpan.Zero), row.Timestamp);
        Assert.Equal("2026-12-02 00:00", Aero.Fids.Application.TenantLocalTime.FormatDateTime(row.Timestamp, _istanbul));
    }

    // ---- snapshots ----

    [Fact(DisplayName = "Snapshots: Added and Deleted give field and value, Modified gives only the changed fields as field, old, new")]
    public async Task Snapshot_shapes()
    {
        var w = await NewWorldAsync();
        var now = w.Clock.GetUtcNow();
        await w.SaveAsync("a", db => db.Add(DisplayClient.Create("Hall", "DepartureFlightList", "G1", null, 2, 1, now)));
        w.Clock.Advance(TimeSpan.FromMinutes(1));
        await w.SaveAsync("a", async db => (await db.Set<DisplayClient>().SingleAsync(Ct))
            .Update("Hall 2", "DepartureFlightList", "G1", "North", 2, true, w.Clock.GetUtcNow()));
        w.Clock.Advance(TimeSpan.FromMinutes(1));
        await w.SaveAsync("a", async db => db.Remove(await db.Set<DisplayClient>().SingleAsync(Ct)));

        var rows = (await w.SearchAsync(new AuditLogQuery("DisplayClientAudit"))).Rows;
        var (deleted, modified, added) = (rows[0], rows[1], rows[2]);
        Assert.Equal(["Deleted", "Modified", "Added"], rows.Select(r => r.Action));
        Assert.Equal("""{"Id":1}""", added.PrimaryKey.Replace(" ", ""));

        Assert.Empty(added.Changes);
        var addedValues = added.Values.ToDictionary(v => v.Field, v => v.Value);
        Assert.Equal("Hall", addedValues["Name"]);
        Assert.Equal("G1", addedValues["Resource Code"] ?? addedValues.GetValueOrDefault("ResourceCode"));
        Assert.Equal("2", addedValues["Screen Count"] ?? addedValues.GetValueOrDefault("ScreenCount"));

        Assert.Empty(modified.Values);
        Assert.Equal(["Location", "Name"], modified.Changes.Select(c => c.Field).Order());
        Assert.Equal(new AuditFieldChange("Name", "Hall", "Hall 2"), modified.Changes.Single(c => c.Field == "Name"));
        Assert.Equal(new AuditFieldChange("Location", null, "North"), modified.Changes.Single(c => c.Field == "Location"));

        Assert.Empty(deleted.Changes);
        var deletedValues = deleted.Values.ToDictionary(v => v.Field, v => v.Value);
        Assert.Equal("Hall 2", deletedValues["Name"]);
        Assert.Equal("North", deletedValues["Location"]);
    }

    [Fact(DisplayName = "The redacted value *** is shown as it is, in Added and in Modified; the real value never reaches the page model")]
    public async Task Redacted_value_stays_redacted()
    {
        var w = await NewWorldAsync();
        await w.SaveAsync("a", db => db.Add(FidsSetting.Create(FidsSettingKeys.SeededTexts, "[\"en/SECRET-TEXT\"]")));
        await w.SaveAsync("a", async db => (await db.Set<FidsSetting>().SingleAsync(Ct)).UpdateValue("[\"en/OTHER-SECRET\"]"));

        var rows = (await w.SearchAsync(new AuditLogQuery("FidsSettingAudit"))).Rows;
        Assert.Equal("***", rows[1].Values.Single(v => v.Field == "Value").Value);
        Assert.Equal(new AuditFieldChange("Value", "***", "***"), rows[0].Changes.Single());
        var everything = string.Concat(rows.SelectMany(r => r.Values.Select(v => v.Value).Concat(r.Changes.SelectMany(c => new[] { c.Old, c.New }))));
        Assert.DoesNotContain("SECRET", everything);
    }

    // ---- refused input ----

    [Fact(DisplayName = "An unknown table name is refused, also a model table that is not an audit table and a table name with SQL in it")]
    public async Task Unknown_table_is_refused()
    {
        var w = await NewWorldAsync();
        foreach (var name in new[] { "Nope", "", "DisplayClient", "User", "displayclientaudit", "DisplayClientAudit\"; DROP TABLE x; --", "audits.DisplayClientAudit" })
        {
            var ex = await Assert.ThrowsAsync<FidsValidationException>(() => w.SearchAsync(new AuditLogQuery(name)));
            Assert.Contains("not an audit table", ex.Message);
        }
    }

    [Fact(DisplayName = "Every one of the 19 tables can be read, also when empty")]
    public async Task Every_table_reads()
    {
        var w = await NewWorldAsync();
        await using var db = FidsDbContextFactory.Create(await postgres.NewDatabaseAsync());
        foreach (var table in new AuditLogService(db).Tables())
        {
            var page = await w.SearchAsync(new AuditLogQuery(table.Name));
            Assert.Equal(0, page.Total);
        }
    }

    // ---- access ----

    [Fact(DisplayName = "The page needs the same role as the Users and Settings pages, and there is no save or delete in the service")]
    public void Page_needs_the_admin_role()
    {
        static string? Roles(Type page) => page.GetCustomAttribute<AuthorizeAttribute>()?.Roles;

        Assert.Equal(FidsRoles.Admin, Roles(typeof(AuditLog)));
        Assert.Equal(Roles(typeof(Users)), Roles(typeof(AuditLog)));
        Assert.Equal(Roles(typeof(Settings)), Roles(typeof(AuditLog)));
        Assert.Equal(["/admin/audit-log"], typeof(AuditLog).GetCustomAttributes<Microsoft.AspNetCore.Components.RouteAttribute>().Select(r => r.Template));

        var methods = typeof(IAuditLogService).GetMethods().Select(m => m.Name).Order();
        Assert.Equal(["SearchAsync", "Tables"], methods);
    }
}
