using Aero.Fids.Application.Persistence;
using Aero.Fids.Domain.Settings;
using Aero.Shared.Application.Tenancy;
using Aero.Shared.Domain;
using Microsoft.EntityFrameworkCore;

namespace Aero.Fids.Application;

public interface ITenantTimeZoneLoader
{
    // Reads the tenant's time zone from FIDS's own settings into ITenantTimeZones. False when the setting is not there.
    Task<bool> LoadAsync(string tenantId, CancellationToken ct);
}

public sealed class TenantTimeZoneLoader(
    IFidsDbContextFactory dbFactory, ITenantStore tenantStore, ITenantTimeZones timeZones, ITenantBoardRemoval? boardRemoval = null,
    ITenantDailyReload? dailyReload = null, ITenantEstimatedTimeLimit? estimatedLimit = null) : ITenantTimeZoneLoader
{
    public async Task<bool> LoadAsync(string tenantId, CancellationToken ct)
    {
        var connectionString = await tenantStore.GetRequiredSettingValueAsync(tenantId, TenantInterfaceSettingConst.FidsConnectionStringKey, ct);
        await using var db = dbFactory.Create(connectionString);
        var settings = await db.FidsSettingSet.AsNoTracking()
            .Where(s => s.Key == FidsSettingKeys.TimeZone || s.Key == FidsSettingKeys.ArrivalRemovalMinutes || s.Key == FidsSettingKeys.DepartureRemovalMinutes
                || s.Key == FidsSettingKeys.DailyReloadTime || s.Key == FidsSettingKeys.EstimatedTimeLimitMinutes)
            .ToDictionaryAsync(s => s.Key, s => s.Value, ct);

        // The times after which flights leave the boards are read with the time zone: both are needed before the first board is loaded.
        boardRemoval?.Set(tenantId, new BoardRemovalMinutes(
            BoardRemoval.Parse(settings.GetValueOrDefault(FidsSettingKeys.ArrivalRemovalMinutes), BoardRemoval.DefaultArrivalMinutes),
            BoardRemoval.Parse(settings.GetValueOrDefault(FidsSettingKeys.DepartureRemovalMinutes), BoardRemoval.DefaultDepartureMinutes)));

        dailyReload?.Set(tenantId, DailyReload.Parse(settings.GetValueOrDefault(FidsSettingKeys.DailyReloadTime)));

        estimatedLimit?.Set(tenantId, EstimatedTimeLimit.Parse(settings.GetValueOrDefault(FidsSettingKeys.EstimatedTimeLimitMinutes)));

        var timeZone = settings.GetValueOrDefault(FidsSettingKeys.TimeZone);
        if (string.IsNullOrWhiteSpace(timeZone))
            return false;

        timeZones.Set(tenantId, timeZone);
        return true;
    }
}
