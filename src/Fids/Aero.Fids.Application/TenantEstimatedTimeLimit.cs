using Aero.Fids.Domain.Settings;
using System.Collections.Concurrent;

namespace Aero.Fids.Application;

/// <summary>
/// The estimated time limit (minutes) of each tenant. Read whenever a payload for a screen is built, so a changed setting applies to the
/// next payload; saving it also sends the connected screens fresh boards. The default holds until the setting is loaded.
/// </summary>
public interface ITenantEstimatedTimeLimit
{
    int Get(string tenantId);
    void Set(string tenantId, int minutes);
}

public sealed class TenantEstimatedTimeLimit : ITenantEstimatedTimeLimit
{
    private readonly ConcurrentDictionary<string, int> _minutes = new(StringComparer.OrdinalIgnoreCase);

    public int Get(string tenantId) => _minutes.TryGetValue(tenantId, out var minutes) ? minutes : EstimatedTimeLimit.DefaultMinutes;

    public void Set(string tenantId, int minutes) => _minutes[tenantId] = minutes;
}
