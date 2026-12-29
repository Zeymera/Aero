using Aero.Fids.Contracts.Responses;

namespace Aero.Fids.Application.DisplayClients;

public interface IDisplayClientGroupService
{
    /// <summary>The root group with everything below it. Creates the root first if the tenant has none yet.</summary>
    Task<DisplayClientGroupNode> GetTreeAsync(CancellationToken ct);

    Task<DisplayClientGroupNode> CreateAsync(string name, long? parentId, CancellationToken ct);
    Task<DisplayClientGroupNode?> RenameAsync(long id, string name, CancellationToken ct);
    Task<DisplayClientGroupNode?> MoveAsync(long id, long parentId, CancellationToken ct);

    /// <summary>What <see cref="DeleteAsync"/> would move; null when the group does not exist.</summary>
    Task<DisplayClientGroupDeletePreview?> PreviewDeleteAsync(long id, CancellationToken ct);

    /// <summary>Deletes a group. Its clients and subgroups move to its parent; null when the group does not exist.</summary>
    Task<DisplayClientGroupDeleteResult?> DeleteAsync(long id, CancellationToken ct);

    /// <summary>Moves a client to another group (a client is in exactly one group). False when the client does not exist.</summary>
    Task<bool> MoveClientAsync(long clientId, long groupId, CancellationToken ct);
}
