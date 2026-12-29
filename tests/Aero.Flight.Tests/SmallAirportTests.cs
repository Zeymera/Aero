using Aero.Flight.Application.OpsFlights.Commands;
using Aero.Flight.Application.OpsFlights;
using Aero.Flight.Application.SmallAirport;
using Aero.Flight.Contracts.Inbound;
using Aero.Flight.Contracts.Requests.Flights;
using Aero.Flight.Domain.Metadatas;
using Aero.Flight.Domain.Ops;
using Aero.Flight.Infrastructure.Persistence;
using Aero.Shared.Application.Managers;
using Microsoft.Extensions.Logging.Abstractions;
using static Aero.Flight.Tests.FlightServices;

namespace Aero.Flight.Tests;

public class SmallAirportTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Config(Dictionary<string, string> values) : IAeroConfigManager
    {
        public Task<string?> GetAsync(string configurationName, CancellationToken ct) =>
            Task.FromResult(values.TryGetValue(configurationName, out var v) ? v : null);

        public Task<int> GetIntAsync(string configurationName, int fallback, CancellationToken ct) =>
            Task.FromResult(values.TryGetValue(configurationName, out var v) && int.TryParse(v, out var i) ? i : fallback);

        public Task<IReadOnlyDictionary<string, string>> GetByPrefixAsync(string prefix, CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(values);

        public Task SetAsync(string configurationName, string value, CancellationToken ct) => Task.CompletedTask;
    }

    private static Config On(params (string Name, string Value)[] more)
    {
        Dictionary<string, string> values = new() { [SmallAirportSettings.EnabledName] = "true" };
        foreach (var (name, value) in more)
            values[name] = value;
        return new Config(values);
    }

    private static Config Off() => new([]);

    private static FlightUpdateService Update(AeroFlightDbContext db, IAeroConfigManager config) => new(
        db, Rules, new FlightCountryTypeResolver(db), new FlightAutoLinker(db), AutoClose, config: config);

    private static SmallAirportFlightProcessor Job(AeroFlightDbContext db, IAeroConfigManager config) =>
        new(db, config, AutoClose, new FixedClock(_now), NullLogger<SmallAirportFlightProcessor>.Instance);

    private static async Task<ArrivalFlight> ArrivalAsync(AeroFlightDbContext db, string number = "100", string status = FlightStatusCodes.Scheduled)
    {
        var (_, flight) = await Creation(db).CreateArrivalAsync(new ArrivalFlightCreationInput("TK", number, _now.AddHours(-2), "LHR"), Ct);
        flight!.FlightUpdateStatus(status);
        await db.SaveChangesAsync(Ct);
        return flight;
    }

    private static async Task<DepartureFlight> DepartureAsync(AeroFlightDbContext db, string number = "101", string status = FlightStatusCodes.Scheduled)
    {
        var (_, flight) = await Creation(db).CreateDepartureAsync(new DepartureFlightCreationInput("TK", number, _now.AddHours(-2), "LHR"), Ct);
        flight!.FlightUpdateStatus(status);
        await db.SaveChangesAsync(Ct);
        return flight;
    }

    [Fact]
    public async Task Settings_are_off_unless_enabled_and_default_to_ten_minutes()
    {
        var off = await SmallAirportSettings.LoadAsync(Off(), Ct);
        var on = await SmallAirportSettings.LoadAsync(On(), Ct);
        var custom = await SmallAirportSettings.LoadAsync(On((SmallAirportSettings.CompleteArrivalAfterOnBlockName, "25"), (SmallAirportSettings.ArrivalTouchdownBeforeOnBlockName, "-3")), Ct);

        Assert.False(off.Enabled);
        Assert.False((await SmallAirportSettings.LoadAsync(null, Ct)).Enabled);
        Assert.Equal(new SmallAirportSettings(true, 10, 10, 10, 10), on);
        Assert.Equal((25, 10), (custom.CompleteArrivalAfterOnBlockMinutes, custom.ArrivalTouchdownBeforeOnBlockMinutes));
    }

    [Fact]
    public async Task A_replace_with_on_block_fills_touchdown_when_the_mode_is_on()
    {
        await using var db = await ContextAsync(nameof(A_replace_with_on_block_fills_touchdown_when_the_mode_is_on));
        var flight = await ArrivalAsync(db);
        var onBlock = _now.AddMinutes(-30);

        await Update(db, On()).ReplaceArrivalAsync(flight.Id, new UpdateArrivalFlightRequest(flight.Sta, "LHR", "J", "TK 100", "SKD", OnBlock: onBlock), Ct);

        Assert.Equal(onBlock.AddMinutes(-10), flight.TouchDown);
        Assert.Equal(onBlock, flight.OnBlock);
    }

    [Fact]
    public async Task The_touchdown_offset_is_configurable()
    {
        await using var db = await ContextAsync(nameof(The_touchdown_offset_is_configurable));
        var flight = await ArrivalAsync(db);
        var onBlock = _now.AddMinutes(-30);

        await Update(db, On((SmallAirportSettings.ArrivalTouchdownBeforeOnBlockName, "4"))).ReplaceArrivalAsync(
            flight.Id, new UpdateArrivalFlightRequest(flight.Sta, "LHR", "J", "TK 100", "SKD", OnBlock: onBlock), Ct);

        Assert.Equal(onBlock.AddMinutes(-4), flight.TouchDown);
    }

    [Fact]
    public async Task A_replace_leaves_touchdown_empty_when_the_mode_is_off()
    {
        await using var db = await ContextAsync(nameof(A_replace_leaves_touchdown_empty_when_the_mode_is_off));
        var flight = await ArrivalAsync(db);

        await Update(db, Off()).ReplaceArrivalAsync(flight.Id, new UpdateArrivalFlightRequest(flight.Sta, "LHR", "J", "TK 100", "SKD", OnBlock: _now.AddMinutes(-30)), Ct);

        Assert.Null(flight.TouchDown);
    }

    [Fact]
    public async Task A_touchdown_already_set_is_never_overwritten()
    {
        await using var db = await ContextAsync(nameof(A_touchdown_already_set_is_never_overwritten));
        var flight = await ArrivalAsync(db);
        var touchDown = _now.AddMinutes(-45);
        flight.RecordTouchDown(touchDown);
        await db.SaveChangesAsync(Ct);

        await Update(db, On()).ReplaceArrivalAsync(flight.Id, new UpdateArrivalFlightRequest(flight.Sta, "LHR", "J", "TK 100", "SKD", OnBlock: _now.AddMinutes(-30)), Ct);

        Assert.Equal(touchDown, flight.TouchDown);
    }

    [Fact]
    public async Task An_inbound_on_block_without_touchdown_fills_it_when_the_mode_is_on()
    {
        await using var db = await ContextAsync(nameof(An_inbound_on_block_without_touchdown_fills_it_when_the_mode_is_on));
        var flight = await ArrivalAsync(db);
        var onBlock = _now.AddMinutes(-30);

        await Update(db, On()).PatchArrivalAsync(flight, new ArrivalFlightUpdated("TK 100", flight.Sta, OnBlock: onBlock), Ct);

        Assert.Equal(onBlock.AddMinutes(-10), flight.TouchDown);
    }

    [Fact]
    public async Task An_inbound_on_block_leaves_touchdown_empty_when_the_mode_is_off()
    {
        await using var db = await ContextAsync(nameof(An_inbound_on_block_leaves_touchdown_empty_when_the_mode_is_off));
        var flight = await ArrivalAsync(db);

        await Update(db, Off()).PatchArrivalAsync(flight, new ArrivalFlightUpdated("TK 100", flight.Sta, OnBlock: _now.AddMinutes(-30)), Ct);

        Assert.Null(flight.TouchDown);
    }

    [Fact]
    public async Task The_job_does_nothing_when_the_mode_is_off()
    {
        await using var db = await ContextAsync(nameof(The_job_does_nothing_when_the_mode_is_off));
        var departure = await DepartureAsync(db);
        departure.RecordOffBlock(_now.AddHours(-1));
        var arrival = await ArrivalAsync(db);
        arrival.RecordOnBlock(_now.AddHours(-1));
        await db.SaveChangesAsync(Ct);

        Assert.Equal(0, await Job(db, Off()).ProcessAsync(Ct));

        Assert.Null(departure.Atd);
        Assert.Equal(FlightStatusCodes.Scheduled, departure.Status);
        Assert.Equal(FlightStatusCodes.Scheduled, arrival.Status);
    }

    [Fact]
    public async Task The_job_sets_atd_and_take_off_once_off_block_plus_n_has_passed()
    {
        await using var db = await ContextAsync(nameof(The_job_sets_atd_and_take_off_once_off_block_plus_n_has_passed));
        var waiting = await DepartureAsync(db, "101");
        waiting.RecordOffBlock(_now.AddMinutes(-5));
        var ready = await DepartureAsync(db, "102");
        ready.RecordOffBlock(_now.AddMinutes(-15));
        await db.SaveChangesAsync(Ct);

        await Job(db, On()).ProcessAsync(Ct);

        Assert.Null(waiting.Atd);
        Assert.Equal(FlightStatusCodes.Scheduled, waiting.Status);
        Assert.Equal(_now.AddMinutes(-5), ready.Atd);
        Assert.Equal(_now.AddMinutes(-5), ready.TakeOff);
        Assert.Equal(FlightStatusCodes.Airborne, ready.Status);
    }

    [Fact]
    public async Task The_job_never_overwrites_an_atd_or_take_off_that_is_set()
    {
        await using var db = await ContextAsync(nameof(The_job_never_overwrites_an_atd_or_take_off_that_is_set));
        var flight = await DepartureAsync(db);
        flight.RecordOffBlock(_now.AddMinutes(-30));
        flight.RecordAtd(_now.AddMinutes(-25));
        flight.RecordTakeOff(_now.AddMinutes(-24));
        await db.SaveChangesAsync(Ct);

        await Job(db, On()).ProcessAsync(Ct);

        Assert.Equal((_now.AddMinutes(-25), _now.AddMinutes(-24)), (flight.Atd, flight.TakeOff));
    }

    [Fact]
    public async Task A_departure_completes_after_atd_plus_n()
    {
        await using var db = await ContextAsync(nameof(A_departure_completes_after_atd_plus_n));
        var recent = await DepartureAsync(db, "101", FlightStatusCodes.Airborne);
        recent.RecordOffBlock(_now.AddMinutes(-9));
        recent.RecordAtd(_now.AddMinutes(-5));
        var old = await DepartureAsync(db, "102", FlightStatusCodes.Airborne);
        old.RecordOffBlock(_now.AddMinutes(-20));
        old.RecordAtd(_now.AddMinutes(-15));
        await db.SaveChangesAsync(Ct);

        await Job(db, On()).ProcessAsync(Ct);

        Assert.Equal(FlightStatusCodes.Airborne, recent.Status);
        Assert.Equal(FlightStatusCodes.Completed, old.Status);
    }

    [Fact]
    public async Task An_arrival_goes_landed_then_on_block_then_completed_from_its_times()
    {
        await using var db = await ContextAsync(nameof(An_arrival_goes_landed_then_on_block_then_completed_from_its_times));
        var landed = await ArrivalAsync(db, "100");
        landed.RecordTouchDown(_now.AddMinutes(-5));
        var onBlock = await ArrivalAsync(db, "101");
        onBlock.RecordTouchDown(_now.AddMinutes(-10));
        onBlock.RecordOnBlock(_now.AddMinutes(-3));
        var done = await ArrivalAsync(db, "102");
        done.RecordTouchDown(_now.AddMinutes(-30));
        done.RecordOnBlock(_now.AddMinutes(-20));
        await db.SaveChangesAsync(Ct);

        await Job(db, On()).ProcessAsync(Ct);

        Assert.Equal(FlightStatusCodes.Landed, landed.Status);
        Assert.Equal(FlightStatusCodes.OnBlock, onBlock.Status);
        Assert.Equal(FlightStatusCodes.Completed, done.Status);
    }

    [Fact]
    public async Task The_completion_delay_is_configurable()
    {
        await using var db = await ContextAsync(nameof(The_completion_delay_is_configurable));
        var flight = await ArrivalAsync(db);
        flight.RecordTouchDown(_now.AddMinutes(-30));
        flight.RecordOnBlock(_now.AddMinutes(-20));
        await db.SaveChangesAsync(Ct);

        await Job(db, On((SmallAirportSettings.CompleteArrivalAfterOnBlockName, "30"))).ProcessAsync(Ct);

        Assert.Equal(FlightStatusCodes.OnBlock, flight.Status);
    }

    [Theory]
    [InlineData(FlightStatusCodes.Cancelled)]
    [InlineData(FlightStatusCodes.Diverted)]
    [InlineData(FlightStatusCodes.Completed)]
    [InlineData(FlightStatusCodes.Invoiced)]
    public async Task The_job_leaves_cancelled_diverted_completed_and_invoiced_flights_alone(string status)
    {
        await using var db = await ContextAsync($"{nameof(The_job_leaves_cancelled_diverted_completed_and_invoiced_flights_alone)}{status}");
        var arrival = await ArrivalAsync(db, "100");
        arrival.RecordOnBlock(_now.AddHours(-1));
        var departure = await DepartureAsync(db, "101");
        departure.RecordOffBlock(_now.AddHours(-1));
        await db.SaveChangesAsync(Ct);
        arrival.FlightUpdateStatus(status);
        departure.FlightUpdateStatus(status);
        await db.SaveChangesAsync(Ct);

        Assert.Equal(0, await Job(db, On()).ProcessAsync(Ct));

        Assert.Equal((status, status), (arrival.Status, departure.Status));
        Assert.Null(departure.Atd);
    }

    [Fact]
    public async Task The_job_never_moves_a_status_backward()
    {
        await using var db = await ContextAsync(nameof(The_job_never_moves_a_status_backward));
        var flight = await ArrivalAsync(db, "100", FlightStatusCodes.OnBlock);
        flight.RecordTouchDown(_now.AddMinutes(-5));
        await db.SaveChangesAsync(Ct);

        await Job(db, On()).ProcessAsync(Ct);

        Assert.Equal(FlightStatusCodes.OnBlock, flight.Status);
    }
}
