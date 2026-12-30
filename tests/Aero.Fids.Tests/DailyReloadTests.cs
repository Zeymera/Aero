using Aero.Fids.Application;
using Aero.Fids.Application.Datasets;
using Aero.Fids.Application.Flights;
using Aero.Fids.Application.Settings;
using Aero.Fids.Domain;
using Aero.Fids.Domain.Settings;
using Aero.Fids.Web.BackgroundServices;
using Aero.Fids.Web.Boards;
using Aero.Shared.Application.Tenancy;
using Aero.Shared.Contracts.Tenancy;
using Microsoft.Extensions.Logging.Abstractions;

namespace Aero.Fids.Tests;

public class DailyReloadTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateTimeOffset Utc(int month, int day, int hour, int minute) => new(2026, month, day, hour, minute, 0, TimeSpan.Zero);

    // ---- the setting ----

    [Theory]
    [InlineData(null, "00:10")]
    [InlineData("", "00:10")]
    [InlineData("   ", "00:10")]
    [InlineData("soon", "00:10")]
    [InlineData("25:00", "00:10")]
    [InlineData("12:60", "00:10")]
    [InlineData("03:30", "03:30")]
    [InlineData("3:30", "03:30")]
    [InlineData("23:59", "23:59")]
    public void An_empty_or_invalid_value_means_ten_past_midnight(string? saved, string expected) =>
        Assert.Equal(expected, DailyReload.Format(DailyReload.Parse(saved)));

    [Fact]
    public async Task The_service_saves_validates_and_publishes_the_time()
    {
        var store = new FakeFidsTenantStore();
        var tenant = new TenantContext(store);
        tenant.Set((await store.FindAsync(FakeFidsTenantStore.TenantId, Ct))!);
        var factory = new InMemoryFidsFactory();
        var db = factory.Create(InMemoryFidsFactory.ConnectionString);
        var daily = new TenantDailyReload();
        var service = new SettingsService(db, new TenantTimeZones(), tenant, new Aero.Fids.Application.Languages.ScreenLanguageRegistry(factory, store), null, daily);

        Assert.Equal(new TimeOnly(0, 10), await service.GetDailyReloadTimeAsync(Ct));

        await service.SetDailyReloadTimeAsync("04:15", Ct);
        Assert.Equal(new TimeOnly(4, 15), await service.GetDailyReloadTimeAsync(Ct));
        Assert.Equal(new TimeOnly(4, 15), daily.Get(FakeFidsTenantStore.TenantId));

        await Assert.ThrowsAsync<FidsValidationException>(() => service.SetDailyReloadTimeAsync("quarter past", Ct));
        Assert.Equal(new TimeOnly(4, 15), daily.Get(FakeFidsTenantStore.TenantId));

        await service.SetDailyReloadTimeAsync("", Ct);
        Assert.Equal(new TimeOnly(0, 10), await service.GetDailyReloadTimeAsync(Ct));
        Assert.Equal(new TimeOnly(0, 10), daily.Get(FakeFidsTenantStore.TenantId));
    }

    [Fact]
    public async Task The_loader_reads_the_time_with_the_time_zone()
    {
        var factory = new InMemoryFidsFactory();
        await using (var db = factory.Create(InMemoryFidsFactory.ConnectionString))
        {
            db.FidsSettingSet.Add(FidsSetting.Create(FidsSettingKeys.DailyReloadTime, "05:45"));
            await db.SaveChangesAsync(Ct);
        }

        var daily = new TenantDailyReload();
        await new TenantTimeZoneLoader(factory, new FakeFidsTenantStore(), new TenantTimeZones(), null, daily)
            .LoadAsync(FakeFidsTenantStore.TenantId, Ct);

        Assert.Equal(new TimeOnly(5, 45), daily.Get(FakeFidsTenantStore.TenantId));
    }

    // ---- the schedule ----

    [Fact]
    public async Task Nothing_runs_before_the_daily_time_and_one_run_happens_at_it()
    {
        var h = new Harness(Utc(12, 10, 0, 5));
        h.AddTenant("LTBA", "Europe/London");

        await h.TickAsync();
        Assert.Empty(h.Reloader.Calls);

        h.Clock.Advance(TimeSpan.FromMinutes(4));
        await h.TickAsync();
        Assert.Empty(h.Reloader.Calls);

        h.Clock.Advance(TimeSpan.FromMinutes(1)); // 00:10
        await h.TickAsync();
        Assert.Equal([("LTBA", true)], h.Reloader.Calls);
    }

    [Fact]
    public async Task The_scheduled_run_asks_for_flights_and_metadata_through_the_button_method()
    {
        var h = new Harness(Utc(12, 10, 0, 30));
        h.AddTenant("LTBA", "Europe/London");

        await h.TickAsync();

        // IBoardReloader.ReloadAsync(tenant, reloadMetadata: true): what the button does with "Also reload metadata" checked.
        Assert.Single(h.Reloader.Calls);
        Assert.True(h.Reloader.Calls[0].ReloadMetadata);
    }

    [Fact]
    public async Task It_runs_once_per_local_date_and_again_on_the_next_date()
    {
        var h = new Harness(Utc(12, 10, 0, 30));
        h.AddTenant("LTBA", "Europe/London");

        await h.TickAsync();
        h.Clock.Advance(TimeSpan.FromHours(10));
        await h.TickAsync();
        h.Clock.Advance(TimeSpan.FromHours(13)); // 11 Dec 23:30
        await h.TickAsync();
        Assert.Single(h.Reloader.Calls);

        h.Clock.Advance(TimeSpan.FromMinutes(45)); // 11 Dec 00:15 local
        await h.TickAsync();
        Assert.Equal(2, h.Reloader.Calls.Count);
    }

    [Fact]
    public async Task A_restart_after_the_daily_time_does_not_reload_because_the_startup_load_counted()
    {
        var h = new Harness(Utc(12, 10, 8, 0));
        h.AddTenant("LTBA", "Europe/London");
        h.StartupLoadSucceeded("LTBA"); // at 08:00

        h.Clock.Advance(TimeSpan.FromMinutes(1));
        await h.TickAsync();

        Assert.Empty(h.Reloader.Calls);
    }

    [Fact]
    public async Task A_restart_before_the_daily_time_still_reloads_at_it()
    {
        var h = new Harness(Utc(12, 10, 0, 2));
        h.AddTenant("LTBA", "Europe/London");
        h.StartupLoadSucceeded("LTBA"); // at 00:02

        h.Clock.Advance(TimeSpan.FromMinutes(1));
        await h.TickAsync();
        Assert.Empty(h.Reloader.Calls);

        h.Clock.Advance(TimeSpan.FromMinutes(7)); // 00:10
        await h.TickAsync();
        Assert.Single(h.Reloader.Calls);
    }

    [Fact]
    public async Task A_restart_after_the_daily_time_with_a_failed_startup_load_reloads()
    {
        var h = new Harness(Utc(12, 10, 8, 0));
        h.AddTenant("LTBA", "Europe/London");
        h.Log.RecordFailure("LTBA", TrackedDatasets.Arrivals, "timeout");
        h.Log.RecordFailure("LTBA", TrackedDatasets.Departures, "timeout");

        await h.TickAsync();

        Assert.Single(h.Reloader.Calls);
    }

    [Fact]
    public async Task A_setting_changed_in_the_settings_page_applies_on_the_next_tick()
    {
        var h = new Harness(Utc(12, 10, 3, 0));
        h.AddTenant("LTBA", "Europe/London");
        h.Daily.Set("LTBA", new TimeOnly(4, 0));

        await h.TickAsync();
        Assert.Empty(h.Reloader.Calls);

        h.Daily.Set("LTBA", new TimeOnly(3, 0)); // changed while the app runs
        await h.TickAsync();
        Assert.Single(h.Reloader.Calls);
    }

    [Fact]
    public async Task An_unset_time_uses_the_default_ten_past_midnight()
    {
        var h = new Harness(Utc(12, 10, 0, 9));
        h.AddTenant("LTBA", "Europe/London");

        await h.TickAsync();
        Assert.Empty(h.Reloader.Calls);

        h.Clock.Advance(TimeSpan.FromMinutes(1));
        await h.TickAsync();
        Assert.Single(h.Reloader.Calls);
    }

    [Fact]
    public async Task A_daily_time_skipped_by_the_spring_forward_hour_runs_at_the_first_tick_after_it()
    {
        // Amsterdam, 28 March 2027: 02:00 CET becomes 03:00 CEST at 01:00 UTC. 02:30 does not exist.
        var h = new Harness(new DateTimeOffset(2027, 3, 28, 0, 30, 0, TimeSpan.Zero));
        h.AddTenant("LTBA", "Europe/Amsterdam");
        h.Daily.Set("LTBA", new TimeOnly(2, 30));
        h.StartupLoadSucceeded("LTBA", new DateTimeOffset(2027, 3, 27, 12, 0, 0, TimeSpan.Zero));

        await h.TickAsync(); // 01:30 local
        Assert.Empty(h.Reloader.Calls);

        h.Clock.Advance(TimeSpan.FromMinutes(30)); // 01:00 UTC = 03:00 local
        await h.TickAsync();
        Assert.Single(h.Reloader.Calls);

        h.Clock.Advance(TimeSpan.FromMinutes(1));
        await h.TickAsync();
        Assert.Single(h.Reloader.Calls);
    }

    [Fact]
    public async Task An_hour_that_happens_twice_runs_once()
    {
        // Amsterdam, 25 October 2026: 03:00 CEST goes back to 02:00 CET at 01:00 UTC, so 02:30 happens at 00:30 UTC and at 01:30 UTC.
        var h = new Harness(new DateTimeOffset(2026, 10, 25, 0, 29, 0, TimeSpan.Zero));
        h.AddTenant("LTBA", "Europe/Amsterdam");
        h.Daily.Set("LTBA", new TimeOnly(2, 30));
        h.StartupLoadSucceeded("LTBA", new DateTimeOffset(2026, 10, 24, 12, 0, 0, TimeSpan.Zero));

        await h.TickAsync();
        Assert.Empty(h.Reloader.Calls);

        h.Clock.Advance(TimeSpan.FromMinutes(1)); // 00:30 UTC = 02:30 CEST
        await h.TickAsync();
        Assert.Single(h.Reloader.Calls);

        h.Clock.Advance(TimeSpan.FromHours(1)); // 01:30 UTC = 02:30 CET, the second time
        await h.TickAsync();
        Assert.Single(h.Reloader.Calls);
    }

    [Fact]
    public async Task Airports_in_different_time_zones_are_independent()
    {
        // 21:00 UTC: 23:00 in Athens (winter UTC+2), 21:00 in London, 06:00 next day in Tokyo.
        var h = new Harness(Utc(12, 10, 21, 0));
        h.AddTenant("LGAV", "Europe/Athens");
        h.AddTenant("EGLL", "Europe/London");
        h.AddTenant("RJTT", "Asia/Tokyo");
        h.StartupLoadSucceeded("LGAV", Utc(12, 10, 10, 0));
        h.StartupLoadSucceeded("EGLL", Utc(12, 10, 10, 0));
        h.StartupLoadSucceeded("RJTT", Utc(12, 10, 10, 0)); // 19:00 Tokyo on the 10th: before the next day's slot

        await h.TickAsync();
        Assert.Equal(["RJTT"], h.Reloader.Calls.Select(c => c.TenantId).ToList()); // 06:00 on the 11th is past 00:10 and not done

        h.Clock.Advance(TimeSpan.FromHours(2) + TimeSpan.FromMinutes(10)); // 23:10 UTC: 01:10 Athens on the 11th, 23:10 London
        await h.TickAsync();
        Assert.Equal(["RJTT", "LGAV"], h.Reloader.Calls.Select(c => c.TenantId).ToList());

        h.Clock.Advance(TimeSpan.FromMinutes(60)); // 00:10 UTC on the 11th: London's slot
        await h.TickAsync();
        Assert.Equal(["RJTT", "LGAV", "EGLL"], h.Reloader.Calls.Select(c => c.TenantId).ToList());
    }

    [Fact]
    public async Task An_airport_whose_time_zone_is_not_known_is_skipped_until_it_is_known()
    {
        var h = new Harness(Utc(12, 10, 8, 0));
        h.Tenants.Add("LTBA"); // no zone set

        await h.TickAsync();
        Assert.Empty(h.Reloader.Calls);

        h.Zones.Set("LTBA", "Europe/London");
        await h.TickAsync();
        Assert.Single(h.Reloader.Calls);
    }

    [Fact]
    public async Task A_failed_reload_is_tried_again_every_five_minutes_until_it_works()
    {
        var h = new Harness(Utc(12, 10, 0, 10));
        h.AddTenant("LTBA", "Europe/London");
        h.Reloader.Results.Enqueue(Failure("timeout"));
        h.Reloader.Results.Enqueue(Failure("timeout"));

        await h.TickAsync(); // fails
        Assert.Single(h.Reloader.Calls);

        for (var minute = 0; minute < 4; minute++)
        {
            h.Clock.Advance(TimeSpan.FromMinutes(1));
            await h.TickAsync();
        }

        Assert.Single(h.Reloader.Calls); // 00:14: not yet

        h.Clock.Advance(TimeSpan.FromMinutes(1)); // 00:15
        await h.TickAsync();
        Assert.Equal(2, h.Reloader.Calls.Count); // fails again

        h.Clock.Advance(TimeSpan.FromMinutes(5)); // 00:20 works
        await h.TickAsync();
        Assert.Equal(3, h.Reloader.Calls.Count);

        h.Clock.Advance(TimeSpan.FromMinutes(5));
        await h.TickAsync();
        h.Clock.Advance(TimeSpan.FromHours(5));
        await h.TickAsync();
        Assert.Equal(3, h.Reloader.Calls.Count); // done for the date
    }

    [Fact]
    public async Task A_reload_that_could_not_refresh_the_metadata_counts_as_failed()
    {
        var h = new Harness(Utc(12, 10, 0, 10));
        h.AddTenant("LTBA", "Europe/London");
        h.Reloader.Results.Enqueue(new BoardReloadResult(false, null, MetadataRequested: true));

        await h.TickAsync();
        h.Clock.Advance(TimeSpan.FromMinutes(5));
        await h.TickAsync();

        Assert.Equal(2, h.Reloader.Calls.Count);
    }

    [Fact]
    public async Task A_reload_that_throws_is_tried_again_in_five_minutes()
    {
        var h = new Harness(Utc(12, 10, 0, 10));
        h.AddTenant("LTBA", "Europe/London");
        h.Reloader.ThrowNext = true;

        await h.TickAsync();
        h.Clock.Advance(TimeSpan.FromMinutes(5));
        await h.TickAsync();

        Assert.Equal(2, h.Reloader.Calls.Count);
    }

    [Fact]
    public async Task The_retries_stop_when_the_local_date_changes_and_the_next_slot_is_the_new_dates()
    {
        var h = new Harness(Utc(12, 10, 23, 50));
        h.AddTenant("LTBA", "Europe/London");
        h.Daily.Set("LTBA", new TimeOnly(23, 0));
        for (var i = 0; i < 3; i++)
            h.Reloader.Results.Enqueue(Failure("down"));

        await h.TickAsync(); // fails at 23:50
        h.Clock.Advance(TimeSpan.FromMinutes(5));
        await h.TickAsync(); // 23:55 fails again
        Assert.Equal(2, h.Reloader.Calls.Count);

        h.Clock.Advance(TimeSpan.FromMinutes(10)); // 00:05 on the 11th, before the slot 23:00
        await h.TickAsync();
        Assert.Equal(2, h.Reloader.Calls.Count);
    }

    [Fact]
    public async Task A_running_request_postpones_the_scheduled_one_to_the_next_tick()
    {
        var h = new Harness(Utc(12, 10, 0, 10));
        h.AddTenant("LTBA", "Europe/London");
        h.Reloader.Busy.Add("LTBA");

        await h.TickAsync();
        Assert.Empty(h.Reloader.Calls);

        h.Reloader.Busy.Clear();
        h.Clock.Advance(TimeSpan.FromMinutes(1));
        await h.TickAsync();
        Assert.Single(h.Reloader.Calls);
    }

    [Fact]
    public async Task A_running_startup_load_is_not_mistaken_for_no_load()
    {
        // The start-up load is still running at the first tick: it is not logged yet. The scheduler waits, then sees it counted.
        var h = new Harness(Utc(12, 10, 8, 0));
        h.AddTenant("LTBA", "Europe/London");
        h.Reloader.Busy.Add("LTBA");

        await h.TickAsync();
        h.StartupLoadSucceeded("LTBA");
        h.Reloader.Busy.Clear();
        h.Clock.Advance(TimeSpan.FromMinutes(1));
        await h.TickAsync();

        Assert.Empty(h.Reloader.Calls);
    }

    [Fact]
    public void The_next_reload_is_shown_in_airport_local_time()
    {
        var h = new Harness(Utc(12, 10, 21, 0));
        h.AddTenant("LGAV", "Europe/Athens"); // 23:00 on the 10th, past the slot and not done: due at the next tick
        Assert.Equal(new DateTime(2026, 12, 10, 23, 0, 0), h.Scheduler.NextReload("LGAV"));
        Assert.Null(h.Scheduler.NextReload("UNKNOWN"));

        h.Clock.Advance(TimeSpan.FromHours(-20)); // 01:00 UTC on the 10th = 03:00 in Athens; the start-up load at 02:30 local counted
        h.StartupLoadSucceeded("LGAV", Utc(12, 10, 0, 30));
        Assert.Equal(new DateTime(2026, 12, 11, 0, 10, 0), h.Scheduler.NextReload("LGAV"));
    }

    private static BoardReloadResult Failure(string code) => new(false, "failed", ErrorCode: code);

    private sealed class Harness
    {
        public Harness(DateTimeOffset start)
        {
            Clock = new FakeClock(start);
            Log = new DatasetRequestLog(Clock);
            Scheduler = new DailyReloadScheduler(new ListTenantStore(Tenants), Zones, Daily, Reloader, Log, Clock, NullLogger<DailyReloadScheduler>.Instance);
        }

        public FakeClock Clock { get; }
        public List<string> Tenants { get; } = [];
        public TenantTimeZones Zones { get; } = new();
        public TenantDailyReload Daily { get; } = new();
        public FakeReloader Reloader { get; } = new();
        public DatasetRequestLog Log { get; }
        public DailyReloadScheduler Scheduler { get; }

        public void AddTenant(string id, string zone)
        {
            Tenants.Add(id);
            Zones.Set(id, zone);
        }

        public Task TickAsync() => Scheduler.TickAsync(TestContext.Current.CancellationToken);

        // The log stamps with the clock; a request at another time is made by moving the clock for the moment.
        public void StartupLoadSucceeded(string tenantId, DateTimeOffset? at = null)
        {
            var now = Clock.GetUtcNow();
            if (at is { } time)
                Clock.Advance(time - now);
            Log.RecordSuccess(tenantId, TrackedDatasets.Arrivals, 10);
            Log.RecordSuccess(tenantId, TrackedDatasets.Departures, 10);
            Clock.Advance(now - Clock.GetUtcNow());
        }
    }

    private sealed class FakeReloader : IBoardReloader
    {
        public List<(string TenantId, bool ReloadMetadata)> Calls { get; } = [];
        public Queue<BoardReloadResult> Results { get; } = new();
        public HashSet<string> Busy { get; } = [];
        public bool ThrowNext { get; set; }

        public bool IsBusy(string tenantId) => Busy.Contains(tenantId);

        public Task<BoardReloadResult> ReloadAsync(string tenantId, bool reloadMetadata, CancellationToken ct)
        {
            Calls.Add((tenantId, reloadMetadata));
            if (ThrowNext)
            {
                ThrowNext = false;
                throw new InvalidOperationException("RabbitMQ is down");
            }

            return Task.FromResult(Results.Count > 0 ? Results.Dequeue() : new BoardReloadResult(true, null, MetadataRequested: true));
        }
    }

    private sealed class ListTenantStore(List<string> ids) : ITenantStore
    {
        private static TenantInfo Info(string id) => new(id, id, id, true, []);

        public Task<TenantInfo?> FindAsync(string tenantId, CancellationToken ct = default) =>
            Task.FromResult(ids.Contains(tenantId) ? Info(tenantId) : null);

        public Task<IReadOnlyList<TenantInfo>> GetActiveTenantsAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<TenantInfo>>([.. ids.Select(Info)]);

        public void Invalidate() { }
    }
}
