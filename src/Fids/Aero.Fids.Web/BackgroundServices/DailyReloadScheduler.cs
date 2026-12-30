using Aero.Fids.Application;
using Aero.Fids.Application.Datasets;
using Aero.Fids.Application.Flights;
using Aero.Fids.Domain.Settings;
using Aero.Fids.Web.Boards;
using Aero.Shared.Application.Tenancy;
using System.Collections.Concurrent;

namespace Aero.Fids.Web.BackgroundServices;

/// <summary>
/// Once a day, at the time of day set per airport (<see cref="FidsSettingKeys.DailyReloadTime"/>, airport local time, default 00:10), asks Aero Flight
/// for all flights and all metadata through <see cref="IBoardReloader"/>: the same call as the "Request flight data" button with "Also reload
/// metadata". <see cref="TickAsync"/> is called every minute and decides per active tenant:
/// <list type="bullet">
/// <item>Due: the airport's local time is at or past its daily time and this local date has not been done. The local date and time are computed from UTC on
/// every tick with the airport's time zone, so a daily time that does not exist on a spring-forward day is due at the first tick after the gap, and an
/// hour that happens twice cannot run twice (the date is done after the first run). The date is kept in memory.</item>
/// <item>Start-up: the first time a tenant is due after the process started, a flights request that succeeded at or after today's daily time (the
/// start-up load, read from <see cref="IDatasetRequestLog"/>) counts as today's reload. A start-up before the daily time is not counted, so it still reloads.</item>
/// <item>Overlap: while the tenant's start-up load or a reload (the button) is running the tenant is left for the next tick.</item>
/// <item>Failure: the screens keep their data, a warning is logged and the reload is tried again 5 minutes later, until it works or the local date changes.</item>
/// <item>A tenant whose time zone is not known yet is skipped.</item>
/// </list>
/// </summary>
internal sealed class DailyReloadScheduler(
    ITenantStore tenantStore, ITenantTimeZones timeZones, ITenantDailyReload dailyReload, IBoardReloader reloader,
    IDatasetRequestLog requestLog, TimeProvider clock, ILogger<DailyReloadScheduler> logger)
{
    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<string, TenantState> _states = new(StringComparer.OrdinalIgnoreCase);

    public async Task TickAsync(CancellationToken ct)
    {
        var tenants = await tenantStore.GetActiveTenantsAsync(ct);
        await Task.WhenAll(tenants.Select(t => TickTenantAsync(t.Id, ct)));
    }

    /// <summary>The airport local date and time of the next automatic reload, or null while the airport's time zone is not known.</summary>
    public DateTime? NextReload(string tenantId)
    {
        if (!timeZones.IsKnown(tenantId))
            return null;

        var now = clock.GetUtcNow();
        var zone = timeZones.Get(tenantId);
        var local = TenantLocalTime.LocalNow(now, zone);
        var date = DateOnly.FromDateTime(local);
        var time = dailyReload.Get(tenantId);
        var state = _states.GetValueOrDefault(tenantId);

        var doneToday = state?.Done == date || (state is not { Initialised: true } && StartupCounted(tenantId, date, time, zone));
        if (doneToday)
            return date.AddDays(1).ToDateTime(time);
        if (TimeOnly.FromDateTime(local) < time)
            return date.ToDateTime(time);

        var retryAt = state is { FailedDate: { } failed, RetryAt: var at } && failed == date ? at : now;
        return TenantLocalTime.LocalNow(retryAt < now ? now : retryAt, zone);
    }

    private async Task TickTenantAsync(string tenantId, CancellationToken ct)
    {
        using var tenantScope = logger.BeginTenantScope(tenantId);
        try
        {
            if (!timeZones.IsKnown(tenantId))
            {
                logger.LogDebug("Daily reload of tenant {TenantId} skipped: its time zone is not known yet.", tenantId);
                return;
            }

            var now = clock.GetUtcNow();
            var zone = timeZones.Get(tenantId);
            var local = TenantLocalTime.LocalNow(now, zone);
            var date = DateOnly.FromDateTime(local);
            var time = dailyReload.Get(tenantId);
            var state = _states.GetOrAdd(tenantId, _ => new TenantState());

            if (state.Done == date || TimeOnly.FromDateTime(local) < time)
                return;
            if (state.FailedDate == date && now < state.RetryAt)
                return;
            if (reloader.IsBusy(tenantId))
            {
                logger.LogDebug("Daily reload of tenant {TenantId} waits: a request of the airport is running.", tenantId);
                return;
            }

            if (!state.Initialised)
            {
                state.Initialised = true;
                if (StartupCounted(tenantId, date, time, zone))
                {
                    state.Done = date;
                    logger.LogDebug("Daily reload of tenant {TenantId} not needed: the flights were requested at or after {Time} today.", tenantId, DailyReload.Format(time));
                    return;
                }
            }

            await RunAsync(tenantId, state, date, time, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "The daily reload of tenant {TenantId} could not be checked.", tenantId);
        }
    }

    private async Task RunAsync(string tenantId, TenantState state, DateOnly date, TimeOnly time, CancellationToken ct)
    {
        logger.LogInformation(
            "Scheduled reload of flights and metadata of tenant {TenantId} starts (daily time {Time}, airport local date {Date}).",
            tenantId, DailyReload.Format(time), date);

        string? failure = null;
        BoardReloadResult? result = null;
        try
        {
            result = await reloader.ReloadAsync(tenantId, true, ct);
            if (result.Error is not null)
                failure = Describe(result);
            else if (result.MetadataRequested && !result.ReferenceRefreshed)
                failure = "the reference data (metadata) could not be refreshed";
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            failure = ex.Message;
        }

        if (failure is null)
        {
            state.Done = date;
            state.FailedDate = null;
            logger.LogInformation(
                "Scheduled reload of tenant {TenantId} ended: arrivals {Arrivals}, departures {Departures}.",
                tenantId, result!.Arrivals, result.Departures);
        }
        else
        {
            state.FailedDate = date;
            state.RetryAt = clock.GetUtcNow() + RetryAfter;
            logger.LogWarning(
                "Scheduled reload of tenant {TenantId} failed: {Reason}. The screens keep their data; it is tried again in {Minutes} minutes.",
                tenantId, failure, RetryAfter.TotalMinutes);
        }
    }

    private static string Describe(BoardReloadResult result) =>
        string.Join(" ", new[] { result.ErrorCode is { } code ? $"[{code}]" : null, result.Error, result.Reasons is { Count: > 0 } r ? string.Join("; ", r) : null }
            .Where(s => !string.IsNullOrEmpty(s)));

    // The start-up load (or an earlier request) counts as today's reload when both directions succeeded at or after today's daily time.
    private bool StartupCounted(string tenantId, DateOnly date, TimeOnly time, string zone)
    {
        bool AtOrAfter(string dataset) =>
            requestLog.Get(tenantId, dataset)?.LoadedAt is { } loaded
            && TenantLocalTime.LocalNow(loaded, zone) >= date.ToDateTime(time);

        return AtOrAfter(TrackedDatasets.Arrivals) && AtOrAfter(TrackedDatasets.Departures);
    }

    private sealed class TenantState
    {
        public DateOnly? Done { get; set; }
        public DateOnly? FailedDate { get; set; }
        public DateTimeOffset RetryAt { get; set; }
        public bool Initialised { get; set; }
    }
}

/// <summary>Calls <see cref="DailyReloadScheduler.TickAsync"/> every minute.</summary>
internal sealed class DailyReloadService(DailyReloadScheduler scheduler, TimeProvider clock, ILogger<DailyReloadService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await scheduler.TickAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "The daily reload check failed.");
            }
        }
    }
}
