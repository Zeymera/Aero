namespace Aero.Fids.Contracts.Responses;

// One node of the display client tree: its subgroups and the clients directly in it (not those of its subgroups).
public sealed record DisplayClientGroupNode(
    long Id, string Name, long? ParentId, bool IsRoot, int SortOrder,
    IReadOnlyList<DisplayClientGroupNode> Groups, IReadOnlyList<DisplayClientResponse> Clients);

// What deleting a group moves to its parent: the clients directly in it and its direct subgroups.
public sealed record DisplayClientGroupDeletePreview(string Name, string ParentName, int Clients, int Groups);

public sealed record DisplayClientGroupDeleteResult(int MovedClients, int MovedGroups);
