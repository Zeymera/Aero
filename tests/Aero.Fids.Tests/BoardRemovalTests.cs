using Aero.Fids.Application;
using Aero.Fids.Application.FieldMappings;
using Aero.Fids.Application.Flights;
using Aero.Fids.Application.Languages;
using Aero.Fids.Application.Persistence;
using Aero.Fids.Application.Settings;
using Aero.Fids.Application.Statuses;
using Aero.Fids.Domain;
using Aero.Fids.Domain.Flights;
using Aero.Fids.Domain.Settings;
using Aero.Shared.Application.Tenancy;
using Aero.Shared.Domain;
using System.Text.Json;

namespace Aero.Fids.Tests;

public class BoardRemovalTests
{
    private const string _tenantId = "LTBA";
    private static readonly DateTimeOffset _noon = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private static (FlightBoardStore Store, FakeClock Clock, TenantBoardRemoval Removal) Create(int arrival = 45, int departure = 30)
    {
        var clock = new FakeClock(_noon);
        var zones = new TenantTimeZones();
        zones.Set(_tenantId, "UTC");
        var removal = new TenantBoardRemoval();
        removal.Set(_tenantId, new BoardRemovalMinutes(arrival, departure));
        return (new FlightBoardStore(clock, zones, removal), clock, removal);
    }

    private static FidsFlight Arrival(long id, DateTimeOffset? onBlock, string status = InternalFlightStatuses.Landed) =>
        Flights.Make(id, FlightTypes.Arrival, status) with { OnBlockTime = onBlock };

    private static FidsFlight Departure(long id, DateTimeOffset? takeOff, string status = InternalFlightStatuses.Departed) =>
        Flights.Make(id, FlightTypes.Departure, status) with { TakeOffTime = takeOff };

    [Fact]
    public void An_arrival_leaves_after_the_minutes_counted_from_its_on_block_time_not_from_when_FIDS_saw_it()
    {
        var (store, clock, _) = Create(arrival: 20);
        // On block 15 minutes ago, but FIDS only hears of it now: it has 5 minutes left, not 20.
        Assert.True(store.Apply(_tenantId, Arrival(1, _noon.AddMinutes(-15))));

        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Empty(store.Evict());
        Assert.Single(store.GetBoard(_tenantId, FlightTypes.Arrival));

        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Empty(store.GetBoard(_tenantId, FlightTypes.Arrival));
        Assert.Equal(1, Assert.Single(store.Evict()).Flight.FlightId);
    }

    [Fact]
    public void The_boundary_is_the_exact_minute_the_flight_stays_until_the_time_is_past()
    {
        var (store, clock, _) = Create(arrival: 45, departure: 30);
        store.Apply(_tenantId, Arrival(1, _noon));
        store.Apply(_tenantId, Departure(2, _noon));

        clock.Advance(TimeSpan.FromMinutes(30));
        Assert.Empty(store.Evict());

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(2, Assert.Single(store.Evict()).Flight.FlightId);

        clock.Advance(TimeSpan.FromMinutes(15) - TimeSpan.FromSeconds(1));
        Assert.Empty(store.Evict());

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, Assert.Single(store.Evict()).Flight.FlightId);
    }

    [Fact]
    public void A_departure_leaves_after_the_minutes_counted_from_its_take_off_time()
    {
        var (store, clock, _) = Create(departure: 10);
        store.Apply(_tenantId, Departure(1, _noon.AddMinutes(-4)));

        clock.Advance(TimeSpan.FromMinutes(6));
        Assert.Empty(store.Evict());

        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Single(store.Evict());
    }

    [Fact]
    public void Without_the_actual_time_the_window_counts_from_the_status_change_with_the_same_setting()
    {
        var (store, clock, _) = Create(arrival: 20, departure: 5);
        store.Apply(_tenantId, Arrival(1, null));
        store.Apply(_tenantId, Departure(2, null));

        clock.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal(2, Assert.Single(store.Evict()).Flight.FlightId);

        clock.Advance(TimeSpan.FromMinutes(15));
        Assert.Equal(1, Assert.Single(store.Evict()).Flight.FlightId);
    }

    [Fact]
    public void A_flight_that_has_not_landed_or_departed_stays_whatever_its_time_says()
    {
        var (store, _, _) = Create(arrival: 0, departure: 0);
        Assert.True(store.Apply(_tenantId, Arrival(1, _noon.AddHours(-3), InternalFlightStatuses.Scheduled)));
        Assert.True(store.Apply(_tenantId, Departure(2, _noon.AddHours(-3), InternalFlightStatuses.Scheduled)));

        Assert.Empty(store.Evict());
        Assert.Equal(2, store.GetAll(_tenantId).Count);
    }

    [Fact]
    public void Zero_removes_the_flight_as_soon_as_its_time_has_passed()
    {
        var (store, clock, _) = Create(arrival: 0);
        store.Apply(_tenantId, Arrival(1, _noon));
        Assert.Empty(store.Evict());

        clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Single(store.Evict());
    }

    [Fact]
    public void A_changed_setting_applies_to_the_next_read_and_eviction_run()
    {
        var (store, clock, removal) = Create(arrival: 45);
        store.Apply(_tenantId, Arrival(1, _noon));
        clock.Advance(TimeSpan.FromMinutes(30));
        Assert.Single(store.GetBoard(_tenantId, FlightTypes.Arrival));

        removal.Set(_tenantId, new BoardRemovalMinutes(20, 30));

        Assert.Empty(store.GetBoard(_tenantId, FlightTypes.Arrival));
        Assert.Single(store.Evict());
    }

    [Fact]
    public void A_flight_already_past_its_time_when_loaded_does_not_appear()
    {
        var (store, _, _) = Create(arrival: 45, departure: 30);

        Assert.False(store.ApplyIfAbsent(_tenantId, Arrival(1, _noon.AddMinutes(-46))));
        Assert.False(store.ApplyIfAbsent(_tenantId, Departure(2, _noon.AddMinutes(-31))));
        Assert.True(store.ApplyIfAbsent(_tenantId, Arrival(3, _noon.AddMinutes(-44))));
        Assert.True(store.ApplyIfAbsent(_tenantId, Departure(4, _noon.AddMinutes(-29))));

        Assert.Equal([3L, 4L], store.GetAll(_tenantId).Select(f => f.FlightId).Order());
    }

    [Fact]
    public void A_reload_leaves_out_flights_past_their_time_and_reports_them_as_settled()
    {
        var (store, _, _) = Create();
        using var changes = store.TrackLiveChanges(_tenantId);
        var day = new DateOnly(2026, 12, 2);

        var merge = store.Merge(changes, [Arrival(1, _noon.AddMinutes(-50)), Arrival(2, _noon.AddMinutes(-10))], day, day);

        Assert.Equal([1L], merge.Settled.Select(f => f.FlightId));
        Assert.Equal([2L], store.GetAll(_tenantId).Select(f => f.FlightId));
    }

    [Fact]
    public void A_live_update_that_arrives_after_the_time_is_past_removes_the_flight()
    {
        var (store, _, _) = Create();
        Assert.True(store.Apply(_tenantId, Arrival(1, null, InternalFlightStatuses.Scheduled)));

        Assert.False(store.Apply(_tenantId, Arrival(1, _noon.AddMinutes(-60))));

        Assert.False(store.TryGetExisting(_tenantId, FlightTypes.Arrival, 1, out _));
    }

    [Fact]
    public void A_held_hidden_flight_is_removed_by_the_same_rule_but_is_not_reported_as_evicted()
    {
        var (store, clock, _) = Create();
        store.Apply(_tenantId, Arrival(1, _noon), visible: false);

        clock.Advance(TimeSpan.FromMinutes(46));

        Assert.Empty(store.Evict());
        Assert.False(store.TryGetExisting(_tenantId, FlightTypes.Arrival, 1, out _));
    }

    [Fact]
    public void Without_a_settings_provider_the_defaults_are_45_and_30_minutes()
    {
        var clock = new FakeClock(_noon);
        var zones = new TenantTimeZones();
        zones.Set(_tenantId, "UTC");
        var store = new FlightBoardStore(clock, zones);
        store.Apply(_tenantId, Arrival(1, _noon));
        store.Apply(_tenantId, Departure(2, _noon));

        clock.Advance(TimeSpan.FromMinutes(31));
        Assert.Equal(2, Assert.Single(store.Evict()).Flight.FlightId);

        clock.Advance(TimeSpan.FromMinutes(15));
        Assert.Equal(1, Assert.Single(store.Evict()).Flight.FlightId);
    }

    [Fact]
    public void The_field_mapper_reads_on_block_for_arrivals_and_take_off_for_departures_with_their_offsets()
    {
        var mapper = FlightFieldMapper.Build(
        [
            FieldMapping.Create(FidsFlightFields.FlightId, null, "id"),
            FieldMapping.Create(FidsFlightFields.FlightType, null, "type"),
            FieldMapping.Create(FidsFlightFields.OnBlockTime, "Arrival", "flight.onBlock"),
            FieldMapping.Create(FidsFlightFields.TakeOffTime, "Departure", "flight.takeOff"),
        ]);

        var arrival = mapper.Map(JsonDocument.Parse("""{"id":1,"type":"Arrival","flight":{"onBlock":"2026-12-02T10:05:00+03:00"}}""").RootElement, StatusMapper.Build([]));
        Assert.Equal(new DateTimeOffset(2026, 12, 2, 10, 5, 0, TimeSpan.FromHours(3)), arrival!.OnBlockTime);
        Assert.Null(arrival.TakeOffTime);

        var departure = mapper.Map(JsonDocument.Parse("""{"id":2,"type":"Departure","flight":{"takeOff":"2026-12-02T07:30:00Z"}}""").RootElement, StatusMapper.Build([]));
        Assert.Equal(new DateTimeOffset(2026, 12, 2, 7, 30, 0, TimeSpan.Zero), departure!.TakeOffTime);
        Assert.Null(departure.OnBlockTime);

        var unset = mapper.Map(JsonDocument.Parse("""{"id":3,"type":"Arrival","flight":{"onBlock":null}}""").RootElement, StatusMapper.Build([]));
        Assert.Null(unset!.OnBlockTime);
    }

    [Fact]
    public void The_dataset_row_carries_arrivalOnBlock_and_departureTakeOff()
    {
        const string json = """{"arrivalId":1,"flightDate":"2026-12-02","arrivalOnBlock":"2026-12-02T10:05:00+03:00","departureTakeOff":null}""";

        var row = JsonSerializer.Deserialize<MergedFlightRow>(json, JsonSerializerOptions.Web)!;

        Assert.Equal(new DateTimeOffset(2026, 12, 2, 10, 5, 0, TimeSpan.FromHours(3)), row.ArrivalOnBlock);
        Assert.Null(row.DepartureTakeOff);
    }

    [Fact]
    public void The_default_field_mappings_include_the_two_times()
    {
        Assert.Contains(FidsFlightFields.OnBlockTime, FidsFlightFields.All);
        Assert.Contains(FidsFlightFields.TakeOffTime, FidsFlightFields.All);
    }

    [Theory]
    [InlineData(null, 45)]
    [InlineData("", 45)]
    [InlineData("abc", 45)]
    [InlineData("-1", 45)]
    [InlineData("1441", 45)]
    [InlineData("0", 0)]
    [InlineData("1440", 1440)]
    [InlineData("12", 12)]
    public void A_saved_value_outside_the_range_falls_back_to_the_default(string? saved, int expected) =>
        Assert.Equal(expected, BoardRemoval.Parse(saved, 45));

    private sealed class SettingsFixture : IDisposable
    {
        public SettingsFixture()
        {
            var store = new FakeFidsTenantStore();
            var tenant = new TenantContext(store);
            tenant.Set(store.FindAsync(FakeFidsTenantStore.TenantId, CancellationToken.None).Result!);
            Db = Factory.Create(InMemoryFidsFactory.ConnectionString);
            Service = new SettingsService(Db, new TenantTimeZones(), tenant, new ScreenLanguageRegistry(Factory, store), Removal);
        }

        public InMemoryFidsFactory Factory { get; } = new();
        public TenantBoardRemoval Removal { get; } = new();
        public IFidsDbContext Db { get; }
        public SettingsService Service { get; }

        public void Dispose() => (Db as IDisposable)?.Dispose();
    }

    [Fact]
    public async Task The_settings_default_to_45_and_30_and_saving_them_updates_the_store_provider()
    {
        using var s = new SettingsFixture();
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal(new BoardRemovalMinutes(45, 30), await s.Service.GetBoardRemovalAsync(ct));

        await s.Service.SetBoardRemovalAsync(new BoardRemovalMinutes(20, 0), ct);

        Assert.Equal(new BoardRemovalMinutes(20, 0), await s.Service.GetBoardRemovalAsync(ct));
        Assert.Equal(new BoardRemovalMinutes(20, 0), s.Removal.Get(FakeFidsTenantStore.TenantId));
    }

    [Theory]
    [InlineData(-1, 30)]
    [InlineData(1441, 30)]
    [InlineData(45, -5)]
    [InlineData(45, 1441)]
    public async Task Minutes_outside_the_range_are_refused_and_nothing_is_saved(int arrival, int departure)
    {
        using var s = new SettingsFixture();
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<FidsValidationException>(() => s.Service.SetBoardRemovalAsync(new BoardRemovalMinutes(arrival, departure), ct));

        Assert.Equal(new BoardRemovalMinutes(45, 30), await s.Service.GetBoardRemovalAsync(ct));
        Assert.Equal(BoardRemovalMinutes.Default, s.Removal.Get(FakeFidsTenantStore.TenantId));
    }

    [Fact]
    public async Task The_loader_reads_the_saved_times_before_the_first_board_is_loaded()
    {
        var factory = new InMemoryFidsFactory();
        await using (var db = factory.Create(InMemoryFidsFactory.ConnectionString))
        {
            db.FidsSettingSet.Add(FidsSetting.Create(FidsSettingKeys.ArrivalRemovalMinutes, "15"));
            db.FidsSettingSet.Add(FidsSetting.Create(FidsSettingKeys.DepartureRemovalMinutes, "0"));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var removal = new TenantBoardRemoval();
        var loaded = await new TenantTimeZoneLoader(factory, new FakeFidsTenantStore(), new TenantTimeZones(), removal)
            .LoadAsync(FakeFidsTenantStore.TenantId, TestContext.Current.CancellationToken);

        Assert.False(loaded); // no time zone saved; the times are still read
        Assert.Equal(new BoardRemovalMinutes(15, 0), removal.Get(FakeFidsTenantStore.TenantId));
    }
}
