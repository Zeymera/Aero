using Aero.Fids.Application.DisplayClients;
using Aero.Fids.Application.Persistence;
using Aero.Fids.Application.ScreenDesigns;
using Aero.Fids.Contracts.Requests;
using Aero.Fids.Contracts.Responses;
using Aero.Fids.Domain;
using Aero.Fids.Domain.Boards;
using Aero.Fids.Infrastructure.Persistence;
using Aero.Shared.Application.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Testcontainers.PostgreSql;

namespace Aero.Fids.Tests;

public class DisplayClientGroupTests
{
    private const string _tenantA = "LTBA";
    private const string _tenantB = "ZZZZ";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class TenantFactory : IFidsDbContextFactory
    {
        private readonly string _run = Guid.NewGuid().ToString();

        public static string ConnectionStringOf(string tenant) => $"Host=db;Database=fids-{tenant}";

        public IFidsDbContext Create(string connectionString) =>
            new FidsDbContext(new DbContextOptionsBuilder<FidsDbContext>().UseInMemoryDatabase(_run + connectionString).Options);
    }

    private sealed class SilentNotifier : IScreenDesignNotifier
    {
        public Task DesignsChangedAsync(string tenantId, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class Tenant(string id) : ITenantContext
    {
        public string TenantId => id;
        public bool IsResolved => true;
        public string? GetSettingValue(string key) => null;
        public Task<string?> GetSettingValueAsync(string key, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public void Set(Aero.Shared.Contracts.Tenancy.TenantInfo tenant) { }
    }

    private sealed class Fixture(TenantFactory factory, string tenant) : IDisposable
    {
        public Fixture(string tenant = _tenantA) : this(new TenantFactory(), tenant) { }

        public TenantFactory Factory => factory;
        public IFidsDbContext Db { get; } = factory.Create(TenantFactory.ConnectionStringOf(tenant));
        public DisplayClientGroupService Groups => new(Db, TimeProvider.System);

        public DisplayClientService Clients =>
            new(Db, new NoRegistry(), new Tenant(tenant), new SilentNotifier());

        public Fixture ForTenant(string other) => new(factory, other);

        public async Task<long> RootAsync() => (await Groups.GetTreeAsync(Ct)).Id;

        public async Task<DisplayClientResponse> ClientAsync(string name, long? groupId = null) =>
            await Clients.CreateAsync(new DisplayClientRequest(name, DisplayClientTypes.DepartureFlightList, null, null, GroupId: groupId), Ct);

        public void Dispose() => Db.Dispose();
    }

    private sealed class NoRegistry : IDisplayClientRegistry
    {
        public Task<DisplayClient?> FindByNameAsync(string tenantId, string name, CancellationToken ct) => throw new NotSupportedException();
        public void Invalidate(string tenantId) { }
    }

    private static IEnumerable<DisplayClientGroupNode> Walk(DisplayClientGroupNode node) => node.Groups.SelectMany(Walk).Prepend(node);

    private static DisplayClientGroupNode Group(DisplayClientGroupNode root, string name) => Walk(root).Single(g => g.Name == name);

    // ---- the root ----

    [Fact]
    public async Task The_tenant_gets_one_root_group_on_first_use()
    {
        using var f = new Fixture();

        var first = await f.Groups.GetTreeAsync(Ct);
        var second = await f.Groups.GetTreeAsync(Ct);

        Assert.True(first.IsRoot);
        Assert.Null(first.ParentId);
        Assert.Equal(DisplayClientGroup.RootName, first.Name);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(1, await f.Db.DisplayClientGroupSet.CountAsync(Ct));
    }

    [Fact]
    public async Task The_root_cannot_be_renamed_moved_or_deleted()
    {
        using var f = new Fixture();
        var root = await f.Groups.GetTreeAsync(Ct);
        var child = await f.Groups.CreateAsync("Terminal A", root.Id, Ct);

        await Assert.ThrowsAsync<FidsValidationException>(() => f.Groups.RenameAsync(root.Id, "Everything", Ct));
        await Assert.ThrowsAsync<FidsValidationException>(() => f.Groups.MoveAsync(root.Id, child.Id, Ct));
        await Assert.ThrowsAsync<FidsValidationException>(() => f.Groups.DeleteAsync(root.Id, Ct));
        await Assert.ThrowsAsync<FidsValidationException>(() => f.Groups.PreviewDeleteAsync(root.Id, Ct));

        var after = await f.Groups.GetTreeAsync(Ct);
        Assert.Equal(DisplayClientGroup.RootName, after.Name);
        Assert.Null(after.ParentId);
    }

    [Fact]
    public async Task A_new_group_without_a_parent_goes_into_the_root()
    {
        using var f = new Fixture();

        var created = await f.Groups.CreateAsync("  Terminal A  ", null, Ct);

        Assert.Equal("Terminal A", created.Name);
        Assert.Equal(await f.RootAsync(), created.ParentId);
        await Assert.ThrowsAsync<FidsValidationException>(() => f.Groups.CreateAsync("  ", null, Ct));
        await Assert.ThrowsAsync<FidsValidationException>(() => f.Groups.CreateAsync("X", 999, Ct));
    }

    // ---- no cycles ----

    [Fact]
    public async Task A_group_cannot_move_into_itself_or_into_its_own_descendants()
    {
        using var f = new Fixture();
        var a = await f.Groups.CreateAsync("A", null, Ct);
        var b = await f.Groups.CreateAsync("B", a.Id, Ct);
        var c = await f.Groups.CreateAsync("C", b.Id, Ct);

        await Assert.ThrowsAsync<FidsValidationException>(() => f.Groups.MoveAsync(a.Id, a.Id, Ct));
        await Assert.ThrowsAsync<FidsValidationException>(() => f.Groups.MoveAsync(a.Id, b.Id, Ct));
        await Assert.ThrowsAsync<FidsValidationException>(() => f.Groups.MoveAsync(a.Id, c.Id, Ct));

        var tree = await f.Groups.GetTreeAsync(Ct);
        Assert.Equal(tree.Id, Group(tree, "A").ParentId);
        Assert.Equal(a.Id, Group(tree, "B").ParentId);
    }

    [Fact]
    public async Task A_group_moves_with_its_subtree_and_its_clients()
    {
        using var f = new Fixture();
        var a = await f.Groups.CreateAsync("A", null, Ct);
        var b = await f.Groups.CreateAsync("B", a.Id, Ct);
        var other = await f.Groups.CreateAsync("Other", null, Ct);
        await f.ClientAsync("DEP-1", b.Id);

        await f.Groups.MoveAsync(a.Id, other.Id, Ct);

        var tree = await f.Groups.GetTreeAsync(Ct);
        Assert.Equal(other.Id, Group(tree, "A").ParentId);
        Assert.Equal("DEP-1", Assert.Single(Group(tree, "B").Clients).Name);
        Assert.Equal(a.Id, Group(tree, "B").ParentId);
    }

    // ---- delete ----

    [Fact]
    public async Task Deleting_a_group_moves_its_clients_and_subgroups_to_its_parent()
    {
        using var f = new Fixture();
        var a = await f.Groups.CreateAsync("A", null, Ct);
        var b = await f.Groups.CreateAsync("B", a.Id, Ct);
        await f.Groups.CreateAsync("B1", b.Id, Ct);
        await f.ClientAsync("DEP-1", b.Id);
        await f.ClientAsync("DEP-2", b.Id);
        await f.ClientAsync("DEP-3", a.Id);

        var preview = await f.Groups.PreviewDeleteAsync(b.Id, Ct);
        var result = await f.Groups.DeleteAsync(b.Id, Ct);

        Assert.Equal(new DisplayClientGroupDeletePreview("B", "A", 2, 1), preview);
        Assert.Equal(new DisplayClientGroupDeleteResult(2, 1), result);
        var tree = await f.Groups.GetTreeAsync(Ct);
        Assert.DoesNotContain(Walk(tree), g => g.Name == "B");
        var parent = Group(tree, "A");
        Assert.Equal(["DEP-1", "DEP-2", "DEP-3"], parent.Clients.Select(c => c.Name).Order().ToArray());
        Assert.Equal("B1", Assert.Single(parent.Groups).Name);
        Assert.Equal(3, await f.Db.DisplayClientSet.CountAsync(Ct));
    }

    [Fact]
    public async Task Deleting_a_group_is_refused_when_a_subgroup_would_clash_with_a_group_in_the_parent()
    {
        using var f = new Fixture();
        var a = await f.Groups.CreateAsync("A", null, Ct);
        var b = await f.Groups.CreateAsync("B", a.Id, Ct);
        await f.Groups.CreateAsync("Gates", b.Id, Ct);
        await f.Groups.CreateAsync("gates", a.Id, Ct);
        await f.ClientAsync("DEP-1", b.Id);

        await Assert.ThrowsAsync<FidsValidationException>(() => f.Groups.DeleteAsync(b.Id, Ct));

        var tree = await f.Groups.GetTreeAsync(Ct);
        Assert.Equal("DEP-1", Assert.Single(Group(tree, "B").Clients).Name);
    }

    [Fact]
    public async Task Deleting_or_previewing_a_group_that_is_not_there_says_so()
    {
        using var f = new Fixture();

        Assert.Null(await f.Groups.DeleteAsync(404, Ct));
        Assert.Null(await f.Groups.PreviewDeleteAsync(404, Ct));
        Assert.Null(await f.Groups.RenameAsync(404, "X", Ct));
        Assert.Null(await f.Groups.MoveAsync(404, 1, Ct));
    }

    // ---- names ----

    [Fact]
    public async Task Sibling_names_are_unique_ignoring_letter_case_but_may_repeat_under_other_parents()
    {
        using var f = new Fixture();
        var a = await f.Groups.CreateAsync("A", null, Ct);
        var b = await f.Groups.CreateAsync("B", null, Ct);
        await f.Groups.CreateAsync("Gates", a.Id, Ct);

        await Assert.ThrowsAsync<FidsValidationException>(() => f.Groups.CreateAsync("GATES", a.Id, Ct));
        await Assert.ThrowsAsync<FidsValidationException>(() => f.Groups.CreateAsync("a", null, Ct));
        var gatesInB = await f.Groups.CreateAsync("Gates", b.Id, Ct);

        // Renaming into a taken name, and moving into a parent that has the name, are refused as well.
        await Assert.ThrowsAsync<FidsValidationException>(() => f.Groups.RenameAsync(b.Id, "a", Ct));
        await Assert.ThrowsAsync<FidsValidationException>(() => f.Groups.MoveAsync(gatesInB.Id, a.Id, Ct));
        // Renaming a group to its own name in another case is fine.
        Assert.Equal("gates", (await f.Groups.RenameAsync(gatesInB.Id, "gates", Ct))!.Name);
    }

    [Fact]
    public async Task A_group_can_be_renamed()
    {
        using var f = new Fixture();
        var a = await f.Groups.CreateAsync("A", null, Ct);

        await f.Groups.RenameAsync(a.Id, " Terminal A ", Ct);

        Assert.Contains(Walk(await f.Groups.GetTreeAsync(Ct)), g => g.Name == "Terminal A");
    }

    // ---- depth ----

    [Fact]
    public async Task Groups_nest_six_levels_deep_counting_the_root_and_no_deeper()
    {
        using var f = new Fixture();
        Assert.Equal(6, DisplayClientGroup.MaxDepth);
        var parent = await f.RootAsync();
        for (var level = 2; level <= DisplayClientGroup.MaxDepth; level++)
            parent = (await f.Groups.CreateAsync($"L{level}", parent, Ct)).Id;

        await Assert.ThrowsAsync<FidsValidationException>(() => f.Groups.CreateAsync("L7", parent, Ct));
    }

    [Fact]
    public async Task A_move_that_would_nest_a_subtree_too_deep_is_refused()
    {
        using var f = new Fixture();
        var parent = await f.RootAsync();
        for (var level = 2; level <= 5; level++)
            parent = (await f.Groups.CreateAsync($"L{level}", parent, Ct)).Id;
        var shallow = await f.Groups.CreateAsync("S", null, Ct);
        await f.Groups.CreateAsync("S1", shallow.Id, Ct);

        // L5 is at depth 5: S (with S1) would end at depth 7, S alone fits at 6.
        await Assert.ThrowsAsync<FidsValidationException>(() => f.Groups.MoveAsync(shallow.Id, parent, Ct));
        var alone = await f.Groups.CreateAsync("Alone", null, Ct);
        await f.Groups.MoveAsync(alone.Id, parent, Ct);
    }

    // ---- one group per client ----

    [Fact]
    public async Task A_new_client_lands_in_the_root_unless_it_names_a_group()
    {
        using var f = new Fixture();
        var a = await f.Groups.CreateAsync("A", null, Ct);

        var inRoot = await f.ClientAsync("DEP-1");
        var inA = await f.ClientAsync("DEP-2", a.Id);

        Assert.Equal(await f.RootAsync(), inRoot.GroupId);
        Assert.Equal(a.Id, inA.GroupId);
        await Assert.ThrowsAsync<FidsValidationException>(() => f.ClientAsync("DEP-3", 999));
    }

    [Fact]
    public async Task A_client_is_in_exactly_one_group_and_moving_it_changes_that_one()
    {
        using var f = new Fixture();
        var a = await f.Groups.CreateAsync("A", null, Ct);
        var b = await f.Groups.CreateAsync("B", null, Ct);
        var client = await f.ClientAsync("DEP-1", a.Id);

        Assert.True(await f.Groups.MoveClientAsync(client.Id, b.Id, Ct));

        var tree = await f.Groups.GetTreeAsync(Ct);
        var holders = Walk(tree).Where(g => g.Clients.Any(c => c.Id == client.Id)).ToList();
        Assert.Equal("B", Assert.Single(holders).Name);
        Assert.False(await f.Groups.MoveClientAsync(404, b.Id, Ct));
        await Assert.ThrowsAsync<FidsValidationException>(() => f.Groups.MoveClientAsync(client.Id, 999, Ct));
    }

    [Fact]
    public async Task Editing_a_client_moves_it_only_when_the_request_names_a_group()
    {
        using var f = new Fixture();
        var a = await f.Groups.CreateAsync("A", null, Ct);
        var b = await f.Groups.CreateAsync("B", null, Ct);
        var client = await f.ClientAsync("DEP-1", a.Id);

        var kept = await f.Clients.UpdateAsync(client.Id,
            new DisplayClientRequest("DEP-1", DisplayClientTypes.DepartureFlightList, null, "Hall"), Ct);
        var moved = await f.Clients.UpdateAsync(client.Id,
            new DisplayClientRequest("DEP-1", DisplayClientTypes.DepartureFlightList, null, "Hall", GroupId: b.Id), Ct);

        Assert.Equal(a.Id, kept!.GroupId);
        Assert.Equal(b.Id, moved!.GroupId);
        await Assert.ThrowsAsync<FidsValidationException>(() => f.Clients.UpdateAsync(client.Id,
            new DisplayClientRequest("DEP-1", DisplayClientTypes.DepartureFlightList, null, null, GroupId: 999), Ct));
    }

    [Fact]
    public async Task Deleting_a_group_never_loses_a_client()
    {
        using var f = new Fixture();
        var a = await f.Groups.CreateAsync("A", null, Ct);
        await f.ClientAsync("DEP-1", a.Id);

        await f.Groups.DeleteAsync(a.Id, Ct);

        var client = await f.Db.DisplayClientSet.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(await f.RootAsync(), client.GroupId);
    }

    // ---- tenants ----

    [Fact]
    public async Task Each_tenant_has_its_own_tree_and_cannot_reach_the_groups_of_another()
    {
        using var a = new Fixture(_tenantA);
        using var b = a.ForTenant(_tenantB);
        var inA = await a.Groups.CreateAsync("Only in A", null, Ct);
        await a.Groups.CreateAsync("Second in A", null, Ct);
        var clientInA = await a.ClientAsync("DEP-1", inA.Id);

        var treeB = await b.Groups.GetTreeAsync(Ct);

        Assert.Empty(treeB.Groups);
        Assert.Empty(treeB.Clients);
        Assert.Equal(DisplayClientGroup.RootName, treeB.Name);
        // A group id of tenant A means nothing in tenant B.
        await Assert.ThrowsAsync<FidsValidationException>(() => b.ClientAsync("DEP-1", inA.Id + 1));
        Assert.Null(await b.Groups.RenameAsync(inA.Id + 1, "Hijacked", Ct));
        Assert.False(await b.Groups.MoveClientAsync(clientInA.Id, treeB.Id, Ct));
        Assert.Equal("Only in A", Group(await a.Groups.GetTreeAsync(Ct), "Only in A").Name);
        Assert.Single(Group(await a.Groups.GetTreeAsync(Ct), "Only in A").Clients);
    }

    // ---- the migration (own PostgreSQL container) ----

    [Fact]
    [Trait("Kind", "Postgres")]
    public async Task The_migration_puts_every_existing_client_in_the_new_root_group()
    {
        await using var container = await StartAsync();
        await using var db = new FidsDbContext(new DbContextOptionsBuilder<FidsDbContext>()
            .UseNpgsql(container.GetConnectionString(), npgsql => npgsql.MigrationsAssembly("Aero.Fids.Migrations")).Options);
        var migrator = db.GetService<IMigrator>();

        // The database as it is before this change, with clients in it.
        await migrator.MigrateAsync("20261229092029_AirlineLogo", Ct);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO \"DisplayClient\" (\"Name\", \"Type\", \"ScreenCount\", \"IsActive\", \"CreatedAt\") VALUES " +
            "('B_Dep_Hall', 'DepartureFlightList', 1, true, now()), ('B_Gate_B01', 'Gate', 1, false, now());", Ct);

        await migrator.MigrateAsync(null, Ct);

        var root = await db.DisplayClientGroupSet.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(DisplayClientGroup.RootName, root.Name);
        Assert.Null(root.ParentId);
        var clients = await db.DisplayClientSet.AsNoTracking().OrderBy(c => c.Name).ToListAsync(Ct);
        Assert.Equal(2, clients.Count);
        Assert.All(clients, c => Assert.Equal(root.Id, c.GroupId));
        Assert.False(clients[1].IsActive);

        // The service works on the migrated database: it finds that root and does not make another one.
        var tree = await new DisplayClientGroupService(db, TimeProvider.System).GetTreeAsync(Ct);
        Assert.Equal(root.Id, tree.Id);
        Assert.Equal(2, tree.Clients.Count);
        Assert.Equal(1, await db.DisplayClientGroupSet.CountAsync(Ct));
        await Assert.ThrowsAsync<DbUpdateException>(async () =>
        {
            db.DisplayClientSet.Add(DisplayClient.Create("X", DisplayClientTypes.Gate, "G1", null, 1, root.Id + 100, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync(Ct);
        });
    }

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
