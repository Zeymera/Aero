using Aero.Fids.Application;
using Aero.Fids.Application.Flights;
using Aero.Fids.Application.ReferenceData;
using Aero.Fids.Application.Statuses;
using Aero.Fids.Domain.Flights;
using Aero.Fids.Application.Datasets;
using Aero.Fids.Domain.ReferenceData;
using Aero.Flight.Contracts.Datasets;
using Aero.Shared.Domain;
using Microsoft.Extensions.Logging.Abstractions;

namespace Aero.Fids.Tests;

public class FlightBoardBootstrapperTests
{
    private const string _tenantId = "LTBA";
    private static readonly DateTimeOffset _now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private sealed class Fixture
    {
        public FakeClock Clock { get; } = new(_now);
        public FakeDatasets Api { get; } = new();
        public TenantTimeZones Zones { get; } = new();
        public FlightBoardStore Store { get; }
        public DatasetRequestLog Log { get; }
        public ReferenceDataStore Reference { get; }
        public FlightBoardBootstrapper Bootstrapper { get; }
        public FakeFlightTypeMappings Types { get; } = new("C", "J");

        public Fixture()
        {
            Store = new FlightBoardStore(Clock, Zones);
            Log = new DatasetRequestLog(Clock);
            Reference = new ReferenceDataStore(Api, Zones, Log, Clock, NullLogger<ReferenceDataStore>.Instance);
            Bootstrapper = new FlightBoardBootstrapper(
                Api, Reference, Store, new FakeStatusMappings(), Types, Zones, Log, Clock, NullLogger<FlightBoardBootstrapper>.Instance);
        }
    }

    [Fact]
    public async Task A_failed_request_is_not_cached_and_the_next_call_after_the_cooldown_asks_again_and_loads()
    {
        var f = new Fixture();
        f.Api.FlightFailure = new DatasetFailure(DatasetFailureCodes.Timeout, "No answer.", true, []);

        await f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Arrival, TestContext.Current.CancellationToken);
        Assert.Equal(1, f.Api.FlightRequests);
        Assert.Empty(f.Store.GetAll(_tenantId));

        // Inside the cooldown a screen connection does not ask again.
        await f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Arrival, TestContext.Current.CancellationToken);
        Assert.Equal(1, f.Api.FlightRequests);

        f.Api.FlightFailure = null;
        f.Clock.Advance(TimeSpan.FromSeconds(11));
        await f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Arrival, TestContext.Current.CancellationToken);

        Assert.Equal(2, f.Api.FlightRequests);
        Assert.Equal([100L], f.Store.GetAll(_tenantId).Select(x => x.FlightId));
    }

    [Fact]
    public async Task Loaded_flights_carry_the_airport_country_and_airline_names_from_the_reference_data()
    {
        var f = new Fixture();

        await f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Arrival, TestContext.Current.CancellationToken);
        await f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Departure, TestContext.Current.CancellationToken);

        var flight = Assert.Single(f.Store.GetAll(_tenantId));
        Assert.Equal("Zeta East", flight.RouteAirportName);
        Assert.Equal("Zetaland", flight.RouteCountryName);
        Assert.Equal("Zeta Air", flight.AirlineName);
        Assert.Equal(1, f.Api.MetadataRequests); // one metadata request per tenant, not per flight type
    }

    [Fact]
    public async Task Loaded_flights_carry_their_code_shares_after_the_operating_designator()
    {
        var f = await Loaded(Arrival(100) with { ArrivalCodeShares = [new MergedCodeShare("LH", "900")] });

        Assert.Equal(
            [new FidsFlightDesignator("ZA", "100", "Zeta Air"), new FidsFlightDesignator("LH", "900")],
            Assert.Single(f.Store.GetAll(_tenantId)).Designators);
    }

    [Fact]
    public async Task A_board_still_loads_with_codes_when_the_reference_data_cannot_be_read()
    {
        var f = new Fixture();
        f.Api.MetadataFailure = new DatasetFailure(DatasetErrorCodes.Unavailable, "Database down.", true, []);

        await f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Arrival, TestContext.Current.CancellationToken);

        var flight = Assert.Single(f.Store.GetAll(_tenantId));
        Assert.Equal("ZME", flight.RouteAirportCode);
        Assert.Null(flight.RouteAirportName);
        Assert.False(f.Reference.IsLoaded(_tenantId));
    }

    [Fact]
    public async Task A_second_call_does_not_ask_again()
    {
        var f = new Fixture();

        await f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Arrival, TestContext.Current.CancellationToken);
        await f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Arrival, TestContext.Current.CancellationToken);
        await f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Departure, TestContext.Current.CancellationToken);

        Assert.Equal(2, f.Api.FlightRequests); // one load per flight type
    }

    [Fact]
    public async Task Concurrent_callers_share_one_request()
    {
        var f = new Fixture();

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Arrival, default)));

        Assert.Equal(1, f.Api.FlightRequests);
    }

    [Fact]
    public async Task The_load_does_not_overwrite_state_a_live_update_already_delivered()
    {
        var f = new Fixture();
        var live = Flights.Make(100, resources: [new FidsResource(ResourceKinds.Gate, "A1", InternalResourceStatuses.Open, "OPN")]);
        f.Store.Apply(_tenantId, live);

        await f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Arrival, TestContext.Current.CancellationToken);

        Assert.True(f.Store.TryGetExisting(_tenantId, FlightTypes.Arrival, 100, out var existing));
        Assert.Equal(InternalResourceStatuses.Open, existing!.Resources.Single().Status);
        Assert.Equal("OPN", existing.Resources.Single().ExternalStatus);
    }

    [Fact]
    public async Task The_load_asks_for_the_tenant_local_days_one_direction_and_no_status_filter()
    {
        var f = new Fixture();
        f.Api.TimeZone = "Africa/Nairobi";
        f.Clock.Advance(TimeSpan.FromHours(9.5)); // 21:30 UTC on 2 Dec = 00:30 on 3 Dec in Zeta North

        await f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Arrival, TestContext.Current.CancellationToken);

        var filters = Assert.Single(f.Api.FlightFilters);
        Assert.Equal(new DateOnly(2026, 12, 2), filters.StartDate);
        Assert.Equal(new DateOnly(2026, 12, 4), filters.EndDate);
        Assert.Equal("A", filters.Direction);
        Assert.Null(filters.FlightTypeCodes);
        Assert.Empty(filters.Statuses!);
        Assert.Empty(filters.Resources!);
        Assert.Equal("Africa/Nairobi", f.Zones.Get(_tenantId));
    }

    [Fact]
    public async Task A_rejected_flight_type_shows_the_error_code_the_reasons_and_the_visible_types()
    {
        var f = new Fixture();
        f.Api.FlightFailure = new DatasetFailure("validation_failed", "Invalid.", false, ["'C' is not a flight type code."]);

        var result = await Reload(f);

        Assert.Equal("validation_failed", result.ErrorCode);
        Assert.Equal(["'C' is not a flight type code."], result.Reasons);
        Assert.Equal(["C", "J"], result.FlightTypeCodes);
    }

    [Fact]
    public async Task A_caller_that_cancels_stops_waiting_but_does_not_cancel_the_shared_load()
    {
        var f = new Fixture();
        f.Api.Gate = new TaskCompletionSource();
        using var cts = new CancellationTokenSource();

        var first = f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Arrival, cts.Token);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);

        var second = f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Arrival, TestContext.Current.CancellationToken);
        f.Api.Gate.SetResult();
        await second;

        Assert.Equal(1, f.Api.FlightRequests);
        Assert.Single(f.Store.GetAll(_tenantId));
    }

    private static MergedFlightRow Arrival(long id, string? gates = "A1", string? number = "100", string? type = null) => new(
        id, null, $"ZA{number}", "ZA", number, null, null, new DateOnly(2026, 12, 2), "SKD", null,
        _now, null, null, null, null, "ZME", null, gates, null, null, null, null, null, null, null, null, null,
        ArrivalFlightTypeCode: type);

    private static MergedFlightRow Departure(long id, string? counters, IReadOnlyList<MergedCounterAllocation>? allocations) => new(
        null, id, $"ZA{id}", null, null, "ZA", id.ToString(), new DateOnly(2026, 12, 2), null, "SKD",
        null, null, _now, null, null, null, "ZME", null, null, null, null, null, null, null, counters, null, null,
        DepartureCounterAllocations: allocations);

    private static async Task<FidsFlight> LoadedDeparture(MergedFlightRow row)
    {
        var f = new Fixture();
        f.Api.Rows = type => type == FlightTypes.Departure ? [row] : [];
        await f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Departure, TestContext.Current.CancellationToken);
        return Assert.Single(f.Store.GetAll(_tenantId));
    }

    [Fact]
    public async Task Each_counter_of_a_departure_gets_its_own_class_and_the_default_when_it_has_none()
    {
        var flight = await LoadedDeparture(Departure(200, "1-3",
            [new("1", "BUSINESS"), new("2", null), new("3", "GHOST")]));

        Assert.Equal(
            [("1", "BUSINESS", "Business"), ("2", "NORMAL", "Normal"), ("3", "GHOST", null)],
            flight.Resources.Where(r => r.Kind == ResourceKinds.Counter).Select(r => (r.Code, r.CounterClassCode, r.CounterClassDescription)));
    }

    [Fact]
    public async Task A_departure_row_without_the_allocation_list_still_gives_its_counters_with_the_default_class()
    {
        var flight = await LoadedDeparture(Departure(201, "7", null));

        var counter = Assert.Single(flight.Resources, r => r.Kind == ResourceKinds.Counter);
        Assert.Equal(("7", "NORMAL"), (counter.Code, counter.CounterClassCode));
    }

    [Fact]
    public async Task A_departure_row_with_an_empty_allocation_list_has_no_counters()
    {
        var flight = await LoadedDeparture(Departure(202, "1-2", []));

        Assert.DoesNotContain(flight.Resources, r => r.Kind == ResourceKinds.Counter);
    }

    private static async Task<Fixture> Loaded(params MergedFlightRow[] arrivals)
    {
        var f = new Fixture();
        f.Api.Rows = type => type == FlightTypes.Arrival ? arrivals : [];
        await f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Arrival, TestContext.Current.CancellationToken);
        return f;
    }

    private static Task<BoardReloadResult> Reload(Fixture f) => f.Bootstrapper.ReloadAsync(_tenantId, TestContext.Current.CancellationToken);

    // Flight 100 is of a visible type (J), flight 101 of type S. One all-types request answers both; the type of each row decides.
    private static readonly IReadOnlyList<MergedFlightRow> _mixedArrivals = [Arrival(100, type: "J"), Arrival(101, type: "S")];

    private static Fixture Mixed()
    {
        var f = new Fixture();
        f.Api.Rows = direction => direction == FlightTypes.Arrival ? _mixedArrivals : [];
        return f;
    }

    [Fact]
    public async Task The_load_makes_one_request_without_flight_types_and_holds_hidden_flights_without_showing_them()
    {
        var f = Mixed();

        await f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Arrival, TestContext.Current.CancellationToken);

        Assert.Equal([100L], f.Store.GetAll(_tenantId).Select(x => x.FlightId));
        Assert.True(f.Store.TryGetExisting(_tenantId, FlightTypes.Arrival, 101, out var held));
        Assert.Equal("S", held!.FlightTypeCode);
        Assert.Null(Assert.Single(f.Api.FlightFilters).FlightTypeCodes);
    }

    [Fact]
    public async Task The_load_keeps_the_on_block_and_take_off_times_and_skips_flights_already_past_their_removal_time()
    {
        var f = new Fixture();
        var fresh = _now.AddMinutes(-10);
        var stale = _now.AddMinutes(-50);
        f.Api.Rows = direction => direction == FlightTypes.Arrival
            ? [Arrival(100, number: "100") with { ArrivalStatus = "LND", ArrivalOnBlock = fresh },
               Arrival(101, number: "101") with { ArrivalStatus = "LND", ArrivalOnBlock = stale }]
            : [Departure(200, null, null) with { DepartureStatus = "DEP", DepartureTakeOff = _now.AddMinutes(-35) },
               Departure(201, null, null) with { DepartureStatus = "DEP", DepartureTakeOff = _now.AddMinutes(-5) }];

        await f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Arrival, TestContext.Current.CancellationToken);
        await f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Departure, TestContext.Current.CancellationToken);

        Assert.True(f.Store.TryGetExisting(_tenantId, FlightTypes.Arrival, 100, out var arrival));
        Assert.Equal(fresh, arrival!.OnBlockTime);
        Assert.True(f.Store.TryGetExisting(_tenantId, FlightTypes.Departure, 201, out var departure));
        Assert.Equal(_now.AddMinutes(-5), departure!.TakeOffTime);
        Assert.False(f.Store.TryGetExisting(_tenantId, FlightTypes.Arrival, 101, out _));
        Assert.False(f.Store.TryGetExisting(_tenantId, FlightTypes.Departure, 200, out _));
    }

    [Fact]
    public async Task A_reload_makes_one_request_per_direction_and_counts_only_the_visible_rows()
    {
        var f = Mixed();
        await f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Arrival, TestContext.Current.CancellationToken);
        var before = f.Api.FlightRequests;

        var result = await Reload(f);

        Assert.Equal(2, f.Api.FlightRequests - before);
        Assert.Equal(1, result.Arrivals!.RowsReceived);
        Assert.Equal(1, result.Arrivals.OnBoard);
    }

    [Fact]
    public async Task A_reload_removes_a_held_flight_whose_type_became_hidden_and_brings_it_back_when_visible_again()
    {
        var f = Mixed();
        await f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Arrival, TestContext.Current.CancellationToken);
        Assert.Equal([100L], f.Store.GetAll(_tenantId).Select(x => x.FlightId));

        // The mapping table changes: S is visible, C and J are not.
        f.Types.Visible = ["S"];
        var result = await Reload(f);

        Assert.Equal([101L], f.Store.GetAll(_tenantId).Select(x => x.FlightId));
        Assert.Equal([100L], result.Previous!.Select(x => x.FlightId));
        Assert.True(f.Store.TryGetExisting(_tenantId, FlightTypes.Arrival, 100, out _));

        f.Types.Visible = ["C", "J"];
        await Reload(f);

        Assert.Equal([100L], f.Store.GetAll(_tenantId).Select(x => x.FlightId));
    }

    [Fact]
    public async Task A_failed_reload_keeps_the_boards_as_they_were()
    {
        var f = Mixed();
        await f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Arrival, TestContext.Current.CancellationToken);
        f.Api.FlightFailure = new DatasetFailure(DatasetFailureCodes.Timeout, "No answer.", true, []);

        var result = await Reload(f);

        Assert.NotNull(result.Error);
        Assert.Equal([100L], f.Store.GetAll(_tenantId).Select(x => x.FlightId));
        Assert.True(f.Store.TryGetExisting(_tenantId, FlightTypes.Arrival, 101, out _));
    }

    [Fact]
    public async Task A_reload_adds_updates_and_removes_flights_and_counts_them()
    {
        var f = await Loaded(Arrival(100), Arrival(101));
        f.Api.Rows = type => type == FlightTypes.Arrival
            ? [Arrival(100, gates: "B2"), Arrival(102), Arrival(103, number: null)]
            : [];

        var result = await Reload(f);

        Assert.Null(result.Error);
        Assert.Equal([100L, 102L], f.Store.GetAll(_tenantId).Select(x => x.FlightId).Order());
        Assert.True(f.Store.TryGetExisting(_tenantId, FlightTypes.Arrival, 100, out var updated));
        Assert.Equal("B2", updated!.Resources.Single().Code);
        Assert.Equal(new BoardReloadCounts(3, 2, 0, 0, 1), result.Arrivals);
        Assert.Equal(new BoardReloadCounts(0, 0, 0, 0, 0), result.Departures);
        Assert.Equal([100L, 101L], result.Previous!.Select(x => x.FlightId).Order());
        Assert.Equal(2, f.Api.MetadataRequests); // the reference data was requested again
    }

    [Fact]
    public async Task A_reload_keeps_live_updates_that_arrive_while_it_loads()
    {
        var f = await Loaded(Arrival(100), Arrival(101));
        f.Api.WhileLoading = () =>
        {
            f.Api.WhileLoading = null;
            f.Store.Apply(_tenantId, Flights.Make(100, resources: [new FidsResource(ResourceKinds.Gate, "C3", null, null)]));
            f.Store.Apply(_tenantId, Flights.Make(200));
            f.Store.Remove(_tenantId, FlightTypes.Arrival, 101, out _);
        };

        await Reload(f);

        Assert.Equal([100L, 200L], f.Store.GetAll(_tenantId).Select(x => x.FlightId).Order());
        Assert.True(f.Store.TryGetExisting(_tenantId, FlightTypes.Arrival, 100, out var live));
        Assert.Equal("C3", live!.Resources.Single().Code);
    }

    [Fact]
    public async Task A_reload_keeps_the_resource_statuses_the_rows_do_not_have()
    {
        var f = await Loaded(Arrival(100));
        f.Store.Apply(_tenantId, Flights.Make(100, resources: [new FidsResource(ResourceKinds.Gate, "A1", InternalResourceStatuses.Open, "OPN")]));

        await Reload(f);

        var flight = Assert.Single(f.Store.GetAll(_tenantId));
        Assert.Equal("OPN", flight.Resources.Single().ExternalStatus);
    }

    [Fact]
    public async Task A_reload_takes_the_code_shares_from_the_rows_and_drops_the_ones_they_no_longer_have()
    {
        var f = await Loaded(Arrival(100) with { ArrivalCodeShares = [new("LH", "900"), new("OS", "800")] });
        f.Api.Rows = type => type == FlightTypes.Arrival ? [Arrival(100) with { ArrivalCodeShares = [new("LH", "900")] }] : [];

        await Reload(f);

        Assert.Equal(["ZA100", "LH900"], Codes());

        f.Api.Rows = type => type == FlightTypes.Arrival ? [Arrival(100)] : [];

        await Reload(f);

        Assert.Equal(["ZA100"], Codes());

        IEnumerable<string> Codes() =>
            Assert.Single(f.Store.GetAll(_tenantId)).Designators.Select(d => d.AirlineCode + d.FlightNumber);
    }

    [Fact]
    public async Task Flights_dated_yesterday_are_loaded_and_the_board_rule_keeps_those_timed_today()
    {
        var yesterday = new DateOnly(2026, 12, 1);
        var timedToday = Arrival(100) with { FlightDate = yesterday };
        var timedYesterday = Arrival(101) with { FlightDate = yesterday, Sta = _now.AddDays(-1) };

        var f = await Loaded(timedToday, timedYesterday);

        Assert.Equal(new DateOnly(2026, 12, 1), Assert.Single(f.Api.FlightFilters).StartDate);
        Assert.Equal(100, Assert.Single(f.Store.GetAll(_tenantId)).FlightId);

        var result = await Reload(f);

        Assert.Equal(yesterday, result.From);
        Assert.Equal(new BoardReloadCounts(2, 1, 0, 1, 0), result.Arrivals);
        Assert.Equal(100, Assert.Single(f.Store.GetAll(_tenantId)).FlightId);

        f.Api.Rows = _ => [];
        await Reload(f);

        Assert.Empty(f.Store.GetAll(_tenantId)); // yesterday was asked for, so a flight missing from the answer is gone
    }

    [Fact]
    public async Task A_reload_keeps_a_flight_of_a_day_it_does_not_ask_for()
    {
        var f = await Loaded();
        f.Store.Apply(_tenantId, Flights.Make(300, flightDate: new DateOnly(2026, 11, 30), estimated: _now.AddHours(1)));

        await Reload(f);

        Assert.Single(f.Store.GetAll(_tenantId));
    }

    [Fact]
    public async Task A_failed_reload_keeps_the_board_and_says_the_code_and_the_reasons()
    {
        var f = await Loaded(Arrival(100));
        f.Api.FlightFailure = new DatasetFailure(
            DatasetErrorCodes.ValidationFailed, "The request is not valid. See details.", false,
            ["filters.endDate: endDate is 6 days after startDate; the maximum is 3."]);

        var result = await Reload(f);

        Assert.Equal("The request is not valid. See details.", result.Error);
        Assert.Equal(DatasetErrorCodes.ValidationFailed, result.ErrorCode);
        Assert.Equal(["filters.endDate: endDate is 6 days after startDate; the maximum is 3."], result.Reasons);
        Assert.Null(result.Arrivals);
        Assert.True(f.Store.TryGetExisting(_tenantId, FlightTypes.Arrival, 100, out _));
    }

    [Fact]
    public async Task A_reload_that_gets_no_answer_says_timeout_and_keeps_the_board()
    {
        var f = await Loaded(Arrival(100));
        f.Api.FlightFailure = new DatasetFailure(DatasetFailureCodes.Timeout, "No answer from Flight within 30 seconds.", true, []);

        var result = await Reload(f);

        Assert.Equal(DatasetFailureCodes.Timeout, result.ErrorCode);
        Assert.True(f.Store.TryGetExisting(_tenantId, FlightTypes.Arrival, 100, out _));
    }

    [Fact]
    public async Task A_reload_with_a_failed_reference_request_still_reloads_the_flights_and_says_so()
    {
        var f = await Loaded(Arrival(100));
        f.Api.MetadataFailure = new DatasetFailure(DatasetErrorCodes.Unavailable, "Database down.", true, []);
        f.Api.Rows = type => type == FlightTypes.Arrival ? [Arrival(100), Arrival(102)] : [];

        var result = await Reload(f);

        Assert.Null(result.Error);
        Assert.False(result.ReferenceRefreshed);
        Assert.Equal(2, f.Store.GetAll(_tenantId).Count);
        Assert.Equal("Zeta East", f.Reference.Get(_tenantId).FindAirport("ZME")?.Name); // the names loaded before stay
    }

    [Fact]
    public async Task The_first_request_uses_utc_days_until_the_time_zone_is_known_and_is_repeated_when_the_local_day_differs()
    {
        var f = new Fixture();
        f.Api.TimeZone = "Africa/Nairobi";
        f.Api.MetadataFailure = new DatasetFailure(DatasetErrorCodes.Unavailable, "Database down.", true, []);
        f.Clock.Advance(TimeSpan.FromHours(9.5)); // 21:30 UTC on 2 Dec = 00:30 on 3 Dec in Zeta North

        await f.Bootstrapper.EnsureBootstrappedAsync(_tenantId, FlightTypes.Arrival, TestContext.Current.CancellationToken);

        Assert.Equal([new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2)], f.Api.FlightFilters.Select(x => x.StartDate!.Value));
        Assert.Equal("Africa/Nairobi", f.Zones.Get(_tenantId));
    }

    [Fact]
    public async Task A_reload_without_metadata_asks_only_for_flights_once_the_time_zone_is_known()
    {
        var f = await Loaded(Arrival(100));
        Assert.Equal(1, f.Api.MetadataRequests);

        var result = await f.Bootstrapper.ReloadAsync(_tenantId, reloadMetadata: false, TestContext.Current.CancellationToken);

        Assert.Null(result.Error);
        Assert.False(result.MetadataRequested);
        Assert.False(result.ReferenceRefreshed);
        Assert.Equal(1, f.Api.MetadataRequests);
        Assert.Equal(3, f.Api.FlightRequests); // the start-up load plus one per direction
    }

    [Fact]
    public async Task A_reload_without_metadata_still_loads_it_first_while_the_time_zone_is_not_known()
    {
        var f = new Fixture();

        var result = await f.Bootstrapper.ReloadAsync(_tenantId, reloadMetadata: false, TestContext.Current.CancellationToken);

        Assert.Null(result.Error);
        Assert.True(result.MetadataRequested);
        Assert.True(result.ReferenceRefreshed);
        Assert.Equal(1, f.Api.MetadataRequests);
    }

    [Fact]
    public async Task A_reload_with_metadata_asks_for_every_list()
    {
        var f = await Loaded(Arrival(100));

        await f.Bootstrapper.ReloadAsync(_tenantId, reloadMetadata: true, TestContext.Current.CancellationToken);

        Assert.Equal(2, f.Api.MetadataRequests);
        Assert.Equal(MetadataDatasetNames.All, f.Api.MetadataFilters[^1].Names);
    }

    [Fact]
    public async Task The_last_request_of_each_direction_is_kept_with_its_time_and_row_count()
    {
        var f = new Fixture();
        f.Api.Rows = type => type == FlightTypes.Arrival ? [Arrival(100), Arrival(101)] : [];

        await Reload(f);

        var arrivals = f.Log.Get(_tenantId, TrackedDatasets.Arrivals)!;
        Assert.True(arrivals.Succeeded);
        Assert.Equal(2, arrivals.Count);
        Assert.Equal(_now, arrivals.At);
        Assert.Equal(0, f.Log.Get(_tenantId, TrackedDatasets.Departures)!.Count);
        Assert.Equal(MetadataDatasetNames.All.Count, MetadataDatasetNames.All.Count(n => f.Log.Get(_tenantId, n) is { Succeeded: true }));
    }

    [Fact]
    public async Task A_failed_flight_request_is_recorded_with_its_reason_and_keeps_the_time_of_the_last_success()
    {
        var f = await Loaded(Arrival(100));
        var loadedAt = f.Log.Get(_tenantId, TrackedDatasets.Arrivals)!.At;
        f.Clock.Advance(TimeSpan.FromMinutes(5));
        f.Api.FlightFailure = new DatasetFailure(DatasetFailureCodes.Timeout, "No answer from Flight within 30 seconds.", true, []);

        await Reload(f);

        var arrivals = f.Log.Get(_tenantId, TrackedDatasets.Arrivals)!;
        Assert.False(arrivals.Succeeded);
        Assert.Equal("No answer from Flight within 30 seconds.", arrivals.Error);
        Assert.Equal(_now.AddMinutes(5), arrivals.At);
        Assert.Equal(loadedAt, arrivals.LoadedAt);
    }

    private sealed class FakeDatasets : IDatasetClient
    {
        private int _flightRequests;
        private int _metadataRequests;
        private readonly List<DatasetFilters> _filters = [];
        private readonly List<DatasetFilters> _metadataFilters = [];

        public DatasetFailure? FlightFailure { get; set; }
        public DatasetFailure? MetadataFailure { get; set; }
        // What the flights dataset answers for each direction; one flight (100, at gate A1) unless a test sets its own.
        public Func<string, IReadOnlyList<MergedFlightRow>>? Rows { get; set; }
        public Action? WhileLoading { get; set; }
        public string TimeZone { get; set; } = "UTC";
        public TaskCompletionSource? Gate { get; set; }
        public int FlightRequests => _flightRequests;
        public int MetadataRequests => _metadataRequests;
        public IReadOnlyList<DatasetFilters> MetadataFilters { get { lock (_metadataFilters) return [.. _metadataFilters]; } }
        public IReadOnlyList<DatasetFilters> FlightFilters { get { lock (_filters) return [.. _filters]; } }

        public async Task<DatasetResult<T>> RequestAsync<T>(string tenantId, string dataset, DatasetFilters filters, CancellationToken ct)
        {
            if (dataset == DatasetNames.Metadata)
            {
                Interlocked.Increment(ref _metadataRequests);
                lock (_metadataFilters) _metadataFilters.Add(filters);
                return Result<T>(MetadataFailure, new ReferenceDatasetData(
                    [new AirportInfo("ZME", "ZME", "ZZME", "Zeta East", "Zeta East", "ZZ")],
                    [new AirlineInfo("ZA", "ZA", "ZTA", "ZETA AIR", "Zeta Air")],
                    [new CountryInfo("ZZ", "Zetaland")], [], [], [], [], [], [], null,
                    [new CounterClassInfo("NORMAL", "Normal", true, 10), new CounterClassInfo("BUSINESS", "Business", false, 20)]));
            }

            Interlocked.Increment(ref _flightRequests);
            lock (_filters) _filters.Add(filters);
            if (Gate is { } gate)
                await gate.Task.WaitAsync(ct);
            if (FlightFailure is null)
                WhileLoading?.Invoke();
            var direction = filters.Direction == "A" ? FlightTypes.Arrival : FlightTypes.Departure;
            return Result<T>(FlightFailure, Rows?.Invoke(direction).ToList() ?? [Arrival(100)]);
        }

        private DatasetResult<T> Result<T>(DatasetFailure? failure, object data) => failure is null
            ? new((T)data, TimeZone, 0, null)
            : new(default, null, 0, failure);
    }

    private sealed class FakeStatusMappings : IStatusMappingRegistry
    {
        private static readonly StatusMapper _mapper = StatusMapper.Build(
            [
                StatusMapping.Create(StatusMappingDimensions.Flight, null, "SKD", InternalFlightStatuses.Scheduled),
                StatusMapping.Create(StatusMappingDimensions.Flight, null, "LND", InternalFlightStatuses.Landed),
                StatusMapping.Create(StatusMappingDimensions.Flight, null, "DEP", InternalFlightStatuses.Departed),
            ]);

        public Task<StatusMapper> GetMapperAsync(string tenantId, CancellationToken ct) => Task.FromResult(_mapper);

        public void Invalidate(string tenantId) { }
    }
}
