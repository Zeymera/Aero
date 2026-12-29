namespace Aero.Fids.Contracts.Requests;

// ParentId: the group to create it in; null for the root group.
public sealed record CreateDisplayClientGroupRequest(string Name, long? ParentId = null);

public sealed record RenameDisplayClientGroupRequest(string Name);

// ParentId: the group that becomes its parent. A group cannot move into itself or one of its own subgroups.
public sealed record MoveDisplayClientGroupRequest(long ParentId);

public sealed record MoveDisplayClientRequest(long GroupId);
