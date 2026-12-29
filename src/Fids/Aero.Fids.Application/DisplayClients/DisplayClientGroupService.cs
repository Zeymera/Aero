using Aero.Fids.Application.Persistence;
using Aero.Fids.Contracts.Responses;
using Aero.Fids.Domain;
using Aero.Fids.Domain.Boards;
using Microsoft.EntityFrameworkCore;

namespace Aero.Fids.Application.DisplayClients;

public sealed class DisplayClientGroupService(IFidsDbContext db, TimeProvider clock) : IDisplayClientGroupService
{
    private const int _maxDepth = DisplayClientGroup.MaxDepth;

    /// <summary>The id of the tenant's root group, created when the tenant has none. The migration creates it, so this only matters for a database made another way.</summary>
    public static async Task<long> EnsureRootAsync(IFidsDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var rootId = await db.DisplayClientGroupSet.Where(g => g.ParentId == null).Select(g => (long?)g.Id).FirstOrDefaultAsync(ct);
        if (rootId is { } id)
            return id;

        var root = DisplayClientGroup.CreateRoot(clock.GetUtcNow());
        db.DisplayClientGroupSet.Add(root);
        await db.SaveChangesAsync(ct);
        return root.Id;
    }

    public async Task<DisplayClientGroupNode> GetTreeAsync(CancellationToken ct)
    {
        await EnsureRootAsync(db, clock, ct);
        return BuildTree(
            await db.DisplayClientGroupSet.AsNoTracking().ToListAsync(ct),
            await db.DisplayClientSet.AsNoTracking().ToListAsync(ct));
    }

    public async Task<DisplayClientGroupNode> CreateAsync(string name, long? parentId, CancellationToken ct)
    {
        name = RequireName(name);
        var groups = await LoadAsync(ct);
        var parent = parentId is { } p ? Find(groups, p) : Root(groups);

        if (DepthOf(groups, parent.Id) + 1 > _maxDepth)
            throw new FidsValidationException($"Groups can be nested {_maxDepth} levels deep, counting the root group. '{parent.Name}' is at the deepest level.");
        RequireFreeName(groups, parent.Id, name, null);

        var created = DisplayClientGroup.Create(name, parent.Id, NextSortOrder(groups, parent.Id), clock.GetUtcNow());
        db.DisplayClientGroupSet.Add(created);
        await db.SaveChangesAsync(ct);
        return Node(created);
    }

    public async Task<DisplayClientGroupNode?> RenameAsync(long id, string name, CancellationToken ct)
    {
        name = RequireName(name);
        var groups = await LoadAsync(ct);
        if (!groups.TryGetValue(id, out var group))
            return null;
        if (group.IsRoot)
            throw new FidsValidationException("The root group cannot be renamed.");

        RequireFreeName(groups, group.ParentId!.Value, name, id);
        group.Rename(name);
        await db.SaveChangesAsync(ct);
        return Node(group);
    }

    public async Task<DisplayClientGroupNode?> MoveAsync(long id, long parentId, CancellationToken ct)
    {
        var groups = await LoadAsync(ct);
        if (!groups.TryGetValue(id, out var group))
            return null;
        if (group.IsRoot)
            throw new FidsValidationException("The root group cannot be moved.");

        var parent = Find(groups, parentId);
        // The new parent must not be the group itself or anything below it, or the group would become its own descendant.
        for (var cursor = parent; cursor is not null; cursor = cursor.ParentId is { } up ? groups[up] : null)
            if (cursor.Id == id)
                throw new FidsValidationException($"'{group.Name}' cannot move into '{parent.Name}': that is the group itself or one of its subgroups.");

        if (DepthOf(groups, parent.Id) + HeightOf(groups, id) > _maxDepth)
            throw new FidsValidationException(
                $"Moving '{group.Name}' there would nest groups deeper than {_maxDepth} levels, counting the root group.");
        RequireFreeName(groups, parent.Id, group.Name, id);

        if (group.ParentId != parent.Id)
        {
            group.MoveTo(parent.Id, NextSortOrder(groups, parent.Id));
            await db.SaveChangesAsync(ct);
        }

        return Node(group);
    }

    public async Task<DisplayClientGroupDeletePreview?> PreviewDeleteAsync(long id, CancellationToken ct)
    {
        var groups = await LoadAsync(ct);
        if (!groups.TryGetValue(id, out var group))
            return null;
        if (group.IsRoot)
            throw new FidsValidationException("The root group cannot be deleted.");

        return new DisplayClientGroupDeletePreview(
            group.Name, groups[group.ParentId!.Value].Name,
            await db.DisplayClientSet.CountAsync(c => c.GroupId == id, ct),
            groups.Values.Count(g => g.ParentId == id));
    }

    public async Task<DisplayClientGroupDeleteResult?> DeleteAsync(long id, CancellationToken ct)
    {
        var groups = await LoadAsync(ct);
        if (!groups.TryGetValue(id, out var group))
            return null;
        if (group.IsRoot)
            throw new FidsValidationException("The root group cannot be deleted.");

        var parentId = group.ParentId!.Value;
        var children = groups.Values.Where(g => g.ParentId == id).OrderBy(g => g.SortOrder).ThenBy(g => g.Name).ToList();

        // Nothing is lost or renamed silently: a subgroup whose name is taken in the parent must be renamed first.
        foreach (var child in children)
            if (groups.Values.Any(g => g.ParentId == parentId && g.Id != id && SameName(g.Name, child.Name)))
                throw new FidsValidationException(
                    $"'{groups[parentId].Name}' already has a group named '{child.Name}'. Rename one of them before deleting '{group.Name}'.");

        var clients = await db.DisplayClientSet.Where(c => c.GroupId == id).ToListAsync(ct);
        var now = clock.GetUtcNow();
        var sortOrder = NextSortOrder(groups, parentId);
        foreach (var child in children)
            child.MoveTo(parentId, sortOrder++);
        foreach (var client in clients)
            client.MoveToGroup(parentId, now);

        db.DisplayClientGroupSet.Remove(group);
        await db.SaveChangesAsync(ct);
        return new DisplayClientGroupDeleteResult(clients.Count, children.Count);
    }

    public async Task<bool> MoveClientAsync(long clientId, long groupId, CancellationToken ct)
    {
        var client = await db.DisplayClientSet.FirstOrDefaultAsync(c => c.Id == clientId, ct);
        if (client is null)
            return false;

        if (!await db.DisplayClientGroupSet.AnyAsync(g => g.Id == groupId, ct))
            throw new FidsValidationException($"Group {groupId} was not found.");

        if (client.GroupId != groupId)
        {
            client.MoveToGroup(groupId, clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
        }

        return true;
    }

    // ---- the tree ----

    private async Task<Dictionary<long, DisplayClientGroup>> LoadAsync(CancellationToken ct)
    {
        await EnsureRootAsync(db, clock, ct);
        return await db.DisplayClientGroupSet.ToDictionaryAsync(g => g.Id, ct);
    }

    private static DisplayClientGroup Root(Dictionary<long, DisplayClientGroup> groups) => groups.Values.First(g => g.IsRoot);

    private static DisplayClientGroup Find(Dictionary<long, DisplayClientGroup> groups, long id) =>
        groups.TryGetValue(id, out var group) ? group : throw new FidsValidationException($"Group {id} was not found.");

    // The root is level 1.
    private static int DepthOf(Dictionary<long, DisplayClientGroup> groups, long id)
    {
        var depth = 1;
        for (var cursor = groups[id]; cursor.ParentId is { } up; cursor = groups[up])
            depth++;
        return depth;
    }

    // The levels of the group and everything below it: 1 for a group without subgroups.
    private static int HeightOf(Dictionary<long, DisplayClientGroup> groups, long id) =>
        1 + groups.Values.Where(g => g.ParentId == id).Select(g => HeightOf(groups, g.Id)).DefaultIfEmpty(0).Max();

    private static int NextSortOrder(Dictionary<long, DisplayClientGroup> groups, long parentId) =>
        groups.Values.Where(g => g.ParentId == parentId).Select(g => g.SortOrder).DefaultIfEmpty(0).Max() + 1;

    private static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static void RequireFreeName(Dictionary<long, DisplayClientGroup> groups, long parentId, string name, long? excludingId)
    {
        if (groups.Values.Any(g => g.ParentId == parentId && g.Id != excludingId && SameName(g.Name, name)))
            throw new FidsValidationException($"'{groups[parentId].Name}' already has a group named '{name}'.");
    }

    private static string RequireName(string? name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            throw new FidsValidationException("Name is required.");
        if (trimmed.Length > DisplayClientGroup.MaxNameLength)
            throw new FidsValidationException($"Name can be at most {DisplayClientGroup.MaxNameLength} characters.");
        return trimmed;
    }

    private static DisplayClientGroupNode Node(DisplayClientGroup g) => new(g.Id, g.Name, g.ParentId, g.IsRoot, g.SortOrder, [], []);

    private static DisplayClientGroupNode BuildTree(List<DisplayClientGroup> groups, List<DisplayClient> clients)
    {
        var byParent = groups.Where(g => g.ParentId is not null).ToLookup(g => g.ParentId!.Value);
        var byGroup = clients.ToLookup(c => c.GroupId);

        DisplayClientGroupNode Build(DisplayClientGroup g) => new(
            g.Id, g.Name, g.ParentId, g.IsRoot, g.SortOrder,
            [.. byParent[g.Id].OrderBy(c => c.SortOrder).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Select(Build)],
            [.. byGroup[g.Id].OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Select(DisplayClientService.ToResponse)]);

        return Build(groups.First(g => g.IsRoot));
    }
}
