using Aero.Fids.Domain.Settings;
using System.Collections.Concurrent;

namespace Aero.Fids.Application;

/// <summary>
/// The time of day (airport local time) of each tenant's automatic reload of flights and metadata. Read by the daily reload service on every
/// tick, so a changed setting applies at the next tick. The default holds until the setting is loaded.
/// </summary>
public interface ITenantDailyReload
{
    TimeOnly Get(string tenantId);
    void Set(string tenantId, TimeOnly time);
}

public sealed class TenantDailyReload : ITenantDailyReload
{
    private readonly ConcurrentDictionary<string, TimeOnly> _times = new(StringComparer.OrdinalIgnoreCase);

    public TimeOnly Get(string tenantId) => _times.TryGetValue(tenantId, out var time) ? time : DailyReload.Default;

    public void Set(string tenantId, TimeOnly time) => _times[tenantId] = time;
}
