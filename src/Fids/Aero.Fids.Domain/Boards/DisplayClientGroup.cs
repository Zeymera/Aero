namespace Aero.Fids.Domain.Boards;

/// <summary>
/// A node of the tree that organises a tenant's display clients. FIDS has one database per tenant, so the tenant is the database.
/// There is exactly one root (no parent), created with the database; it cannot be renamed, moved or deleted. Every display client
/// belongs to exactly one group. Sibling names are unique, ignoring letter case.
/// </summary>
public sealed class DisplayClientGroup
{
    public const int MaxNameLength = 100;
    public const string RootName = "All clients";

    /// <summary>The root counts as depth 1, so a limit of 6 allows the root and five levels of groups below it.</summary>
    public const int MaxDepth = 6;

    public long Id { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public long? ParentId { get; private set; }
    public int SortOrder { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public bool IsRoot => ParentId is null;

    private DisplayClientGroup() { }

    public static DisplayClientGroup CreateRoot(DateTimeOffset now) => new() { Name = RootName, ParentId = null, SortOrder = 0, CreatedAt = now };

    public static DisplayClientGroup Create(string name, long parentId, int sortOrder, DateTimeOffset now) =>
        new() { Name = name, ParentId = parentId, SortOrder = sortOrder, CreatedAt = now };

    public void Rename(string name) => Name = name;

    public void MoveTo(long parentId, int sortOrder)
    {
        ParentId = parentId;
        SortOrder = sortOrder;
    }
}
