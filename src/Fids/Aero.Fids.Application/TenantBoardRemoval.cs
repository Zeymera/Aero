using Aero.Fids.Domain.Settings;
using System.Collections.Concurrent;

namespace Aero.Fids.Application;

/// <summary>
/// How long after on block (arrival) and take-off (departure) each tenant's flights leave the boards. Read by the board store
/// on every read and eviction run, so a changed setting applies at once. The defaults hold until the settings are loaded.
/// </summary>
public interface ITenantBoardRemoval
{
    BoardRemovalMinutes Get(string tenantId);
    void Set(string tenantId, BoardRemovalMinutes minutes);
}

public sealed class TenantBoardRemoval : ITenantBoardRemoval
{
    private readonly ConcurrentDictionary<string, BoardRemovalMinutes> _minutes = new(StringComparer.OrdinalIgnoreCase);

    public BoardRemovalMinutes Get(string tenantId) =>
        _minutes.TryGetValue(tenantId, out var minutes) ? minutes : BoardRemovalMinutes.Default;

    public void Set(string tenantId, BoardRemovalMinutes minutes) => _minutes[tenantId] = minutes;
}
