using Aero.Flight.Application.OpsFlights.Commands;
using Aero.Flight.Application.OpsFlights;
using Aero.Flight.Application.AutoSet;
using Aero.Flight.Contracts.Inbound;
using Aero.Flight.Contracts.Requests.Flights;
using Aero.Flight.Domain.Metadatas;
using Aero.Flight.Domain.Ops;
using Aero.Flight.Infrastructure.Persistence;
using Aero.Flight.Migrations.Seeders;
using Aero.Shared.Application.Tenancy;
using Aero.Shared.Contracts.Tenancy;
using Aero.Shared.Domain;
using Microsoft.EntityFrameworkCore;
using Aero.Shared.Application.Managers;
using Microsoft.Extensions.Logging.Abstractions;
using static Aero.Flight.Tests.FlightServices;

namespace Aero.Flight.Tests;

public class AutoSetTests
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

    private static Config On(params (string Name, string Value)[] more) => With(true, true, more);

    private static Config TouchdownOnly() => With(true, false);

    private static Config TakeOffOnly() => With(false, true);

    private static Config With(bool autoTouchdown, bool autoTakeOff, params (string Name, string Value)[] more)
    {
        Dictionary<string, string> values = new()
        {
            [AutoSetSettings.AutoTouchdownName] = autoTouchdown ? "true" : "false",
            [AutoSetSettings.AutoTakeOffName] = autoTakeOff ? "true" : "false",
        };
        foreach (var (name, value) in more)
            values[name] = value;
        return new Config(values);
    }

    private static Config Off() => new([]);

    private static FlightUpdateService Update(AeroFlightDbContext db, IAeroConfigManager config) => new(
        db, Rules, new FlightCountryTypeResolver(db), new FlightAutoLinker(db), AutoClose, config: config);

    private static AutoSetFlightProcessor Job(AeroFlightDbContext db, IAeroConfigManager config) =>
        new(db, config, AutoClose, new FixedClock(_now), NullLogger<AutoSetFlightProcessor>.Instance);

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
    public async Task Settings_are_off_unless_a_switch_is_on_and_default_to_ten_minutes()
    {
        var off = await AutoSetSettings.LoadAsync(Off(), Ct);
        var on = await AutoSetSettings.LoadAsync(On(), Ct);
        var custom = await AutoSetSettings.LoadAsync(On((AutoSetSettings.CompleteArrivalAfterOnBlockName, "25"), (AutoSetSettings.ArrivalTouchdownBeforeOnBlockName, "-3")), Ct);

        Assert.False(off.Enabled);
        Assert.False((await AutoSetSettings.LoadAsync(null, Ct)).Enabled);
        var touchdownOnly = await AutoSetSettings.LoadAsync(TouchdownOnly(), Ct);
        var takeOffOnly = await AutoSetSettings.LoadAsync(TakeOffOnly(), Ct);
        Assert.Equal((true, false, true), (touchdownOnly.AutoTouchdown, touchdownOnly.AutoTakeOff, touchdownOnly.Enabled));
        Assert.Equal((false, true, true), (takeOffOnly.AutoTouchdown, takeOffOnly.AutoTakeOff, takeOffOnly.Enabled));
        Assert.Equal(new AutoSetSettings(true, true, 10, 10, 10, 10), on);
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

        await Update(db, On((AutoSetSettings.ArrivalTouchdownBeforeOnBlockName, "4"))).ReplaceArrivalAsync(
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

        Assert.Null(departure.TakeOff);
        Assert.Equal(FlightStatusCodes.Scheduled, departure.Status);
        Assert.Equal(FlightStatusCodes.Scheduled, arrival.Status);
    }

    [Fact]
    public async Task The_job_sets_take_off_once_off_block_plus_n_has_passed()
    {
        await using var db = await ContextAsync(nameof(The_job_sets_take_off_once_off_block_plus_n_has_passed));
        var waiting = await DepartureAsync(db, "101");
        waiting.RecordOffBlock(_now.AddMinutes(-5));
        var ready = await DepartureAsync(db, "102");
        ready.RecordOffBlock(_now.AddMinutes(-15));
        await db.SaveChangesAsync(Ct);

        await Job(db, On()).ProcessAsync(Ct);

        Assert.Null(waiting.TakeOff);
        Assert.Equal(FlightStatusCodes.Scheduled, waiting.Status);
        Assert.Equal(_now.AddMinutes(-5), ready.TakeOff);
        Assert.Equal(FlightStatusCodes.Airborne, ready.Status);
    }

    [Fact]
    public async Task The_job_never_overwrites_a_take_off_that_is_set()
    {
        await using var db = await ContextAsync(nameof(The_job_never_overwrites_a_take_off_that_is_set));
        var flight = await DepartureAsync(db);
        flight.RecordOffBlock(_now.AddMinutes(-30));
        flight.RecordTakeOff(_now.AddMinutes(-24));
        await db.SaveChangesAsync(Ct);

        await Job(db, On()).ProcessAsync(Ct);

        Assert.Equal(_now.AddMinutes(-24), flight.TakeOff);
    }

    [Fact]
    public async Task A_departure_completes_after_take_off_plus_n()
    {
        await using var db = await ContextAsync(nameof(A_departure_completes_after_take_off_plus_n));
        var recent = await DepartureAsync(db, "101", FlightStatusCodes.Airborne);
        recent.RecordOffBlock(_now.AddMinutes(-9));
        recent.RecordTakeOff(_now.AddMinutes(-5));
        var old = await DepartureAsync(db, "102", FlightStatusCodes.Airborne);
        old.RecordOffBlock(_now.AddMinutes(-20));
        old.RecordTakeOff(_now.AddMinutes(-15));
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

        await Job(db, On((AutoSetSettings.CompleteArrivalAfterOnBlockName, "30"))).ProcessAsync(Ct);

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
        Assert.Null(departure.TakeOff);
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

    [Fact]
    public async Task The_arrival_half_alone_fills_touchdown_and_moves_arrivals_but_leaves_departures()
    {
        await using var db = await ContextAsync(nameof(The_arrival_half_alone_fills_touchdown_and_moves_arrivals_but_leaves_departures));
        var arrival = await ArrivalAsync(db, "100");
        arrival.RecordOnBlock(_now.AddMinutes(-30));
        var departure = await DepartureAsync(db, "101");
        departure.RecordOffBlock(_now.AddMinutes(-30));
        await db.SaveChangesAsync(Ct);

        await Job(db, TouchdownOnly()).ProcessAsync(Ct);

        Assert.Equal(_now.AddMinutes(-40), arrival.TouchDown);
        Assert.Equal(FlightStatusCodes.Completed, arrival.Status);
        Assert.Null(departure.TakeOff);
        Assert.Equal(FlightStatusCodes.Scheduled, departure.Status);
    }

    [Fact]
    public async Task The_departure_half_alone_sets_take_off_and_moves_departures_but_leaves_arrivals()
    {
        await using var db = await ContextAsync(nameof(The_departure_half_alone_sets_take_off_and_moves_departures_but_leaves_arrivals));
        var arrival = await ArrivalAsync(db, "100");
        arrival.RecordOnBlock(_now.AddMinutes(-30));
        var departure = await DepartureAsync(db, "101");
        departure.RecordOffBlock(_now.AddMinutes(-30));
        await db.SaveChangesAsync(Ct);

        await Job(db, TakeOffOnly()).ProcessAsync(Ct);

        Assert.Equal(_now.AddMinutes(-20), departure.TakeOff);
        Assert.Equal(FlightStatusCodes.Completed, departure.Status);
        Assert.Null(arrival.TouchDown);
        Assert.Equal(FlightStatusCodes.Scheduled, arrival.Status);
    }

    [Fact]
    public async Task Both_halves_on_move_arrivals_and_departures()
    {
        await using var db = await ContextAsync(nameof(Both_halves_on_move_arrivals_and_departures));
        var arrival = await ArrivalAsync(db, "100");
        arrival.RecordOnBlock(_now.AddMinutes(-30));
        var departure = await DepartureAsync(db, "101");
        departure.RecordOffBlock(_now.AddMinutes(-30));
        await db.SaveChangesAsync(Ct);

        Assert.Equal(2, await Job(db, On()).ProcessAsync(Ct));

        Assert.Equal((FlightStatusCodes.Completed, FlightStatusCodes.Completed), (arrival.Status, departure.Status));
    }

    [Fact]
    public async Task Both_halves_off_change_nothing()
    {
        await using var db = await ContextAsync(nameof(Both_halves_off_change_nothing));
        var arrival = await ArrivalAsync(db, "100");
        arrival.RecordOnBlock(_now.AddMinutes(-30));
        var departure = await DepartureAsync(db, "101");
        departure.RecordOffBlock(_now.AddMinutes(-30));
        await db.SaveChangesAsync(Ct);

        Assert.Equal(0, await Job(db, With(false, false)).ProcessAsync(Ct));

        Assert.Null(arrival.TouchDown);
        Assert.Null(departure.TakeOff);
    }

    [Fact]
    public async Task The_take_off_switch_alone_does_not_fill_touchdown_from_the_api_or_messages()
    {
        await using var db = await ContextAsync(nameof(The_take_off_switch_alone_does_not_fill_touchdown_from_the_api_or_messages));
        var flight = await ArrivalAsync(db);

        await Update(db, TakeOffOnly()).PatchArrivalAsync(flight, new ArrivalFlightUpdated("TK 100", flight.Sta, OnBlock: _now.AddMinutes(-30)), Ct);
        Assert.Null(flight.TouchDown);

        await Update(db, TouchdownOnly()).PatchArrivalAsync(flight, new ArrivalFlightUpdated("TK 100", flight.Sta, OnBlock: _now.AddMinutes(-30)), Ct);
        Assert.Equal(_now.AddMinutes(-40), flight.TouchDown);
    }

    private sealed class NoTenant : ITenantContext
    {
        public string TenantId => "test";
        public bool IsResolved => true;
        public string? GetSettingValue(string key) => null;
        public Task<string?> GetSettingValueAsync(string key, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public void Set(TenantInfo tenant) { }
    }

    private static async Task<Dictionary<string, string?>> SeededAsync(AeroFlightDbContext db) =>
        await db.AeroConfigurationSet.Where(c => c.ConfigurationName.StartsWith("AutoSet.")).ToDictionaryAsync(c => c.ConfigurationName, c => c.Value, Ct);

    [Theory]
    [InlineData("true", "true")]
    [InlineData("false", "false")]
    [InlineData(null, "false")]
    public async Task The_seeder_carries_the_old_switch_over_and_removes_every_old_key(string? legacy, string expected)
    {
        await using var db = await ContextAsync($"{nameof(The_seeder_carries_the_old_switch_over_and_removes_every_old_key)}{legacy}");
        if (legacy is not null)
            db.AeroConfigurationSet.Add(AeroConfiguration.Create("SmallAirport.Enabled", legacy, "bool"));
        db.AeroConfigurationSet.Add(AeroConfiguration.Create("SmallAirport.DepartureAtdAfterOffBlockMinutes", "7", "int"));
        db.AeroConfigurationSet.Add(AeroConfiguration.Create("SmallAirport.CompleteArrivalAfterOnBlockMinutes", "25", "int"));
        await db.SaveChangesAsync(Ct);

        await new AeroConfigSeeder(db, new NoTenant(), NullLogger<AeroConfigSeeder>.Instance).SeedAutoSetAsync(Ct);

        var rows = await SeededAsync(db);
        Assert.Equal(expected, rows[AutoSetSettings.AutoTouchdownName]);
        Assert.Equal(expected, rows[AutoSetSettings.AutoTakeOffName]);
        Assert.Equal("7", rows[AutoSetSettings.DepartureTakeOffAfterOffBlockName]);
        Assert.Equal("25", rows[AutoSetSettings.CompleteArrivalAfterOnBlockName]);
        Assert.Equal("10", rows[AutoSetSettings.ArrivalTouchdownBeforeOnBlockName]);
        Assert.Equal("10", rows[AutoSetSettings.CompleteDepartureAfterTakeOffName]);
        Assert.Equal(6, rows.Count);
        Assert.DoesNotContain(await db.AeroConfigurationSet.ToListAsync(Ct), c => c.ConfigurationName.StartsWith("SmallAirport.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_seeder_never_changes_a_new_key_that_exists()
    {
        await using var db = await ContextAsync(nameof(The_seeder_never_changes_a_new_key_that_exists));
        db.AeroConfigurationSet.Add(AeroConfiguration.Create("SmallAirport.Enabled", "true", "bool"));
        db.AeroConfigurationSet.Add(AeroConfiguration.Create("SmallAirport.CompleteArrivalAfterOnBlockMinutes", "25", "int"));
        db.AeroConfigurationSet.Add(AeroConfiguration.Create(AutoSetSettings.AutoTakeOffName, "false", "bool"));
        db.AeroConfigurationSet.Add(AeroConfiguration.Create(AutoSetSettings.CompleteArrivalAfterOnBlockName, "3", "int"));
        await db.SaveChangesAsync(Ct);
        var seeder = new AeroConfigSeeder(db, new NoTenant(), NullLogger<AeroConfigSeeder>.Instance);

        await seeder.SeedAutoSetAsync(Ct);
        await seeder.SeedAutoSetAsync(Ct);

        var rows = await SeededAsync(db);
        Assert.Equal(("true", "false", "3"), (rows[AutoSetSettings.AutoTouchdownName], rows[AutoSetSettings.AutoTakeOffName], rows[AutoSetSettings.CompleteArrivalAfterOnBlockName]));
        Assert.DoesNotContain("SmallAirport.Enabled", rows.Keys);
    }

    [Fact]
    public async Task A_cleared_touchdown_stays_cleared_on_save_but_the_job_fills_it_again_while_on_block_is_set()
    {
        await using var db = await ContextAsync(nameof(A_cleared_touchdown_stays_cleared_on_save_but_the_job_fills_it_again_while_on_block_is_set));
        var flight = await ArrivalAsync(db);
        flight.RecordTouchDown(_now.AddMinutes(-30));
        flight.RecordOnBlock(_now.AddMinutes(-20));
        await db.SaveChangesAsync(Ct);

        await Update(db, TouchdownOnly()).ReplaceArrivalAsync(flight.Id,
            new UpdateArrivalFlightRequest(flight.Sta, "LHR", "J", "100", flight.Status, ClearTouchDown: true), Ct);
        Assert.Null(flight.TouchDown);

        await Job(db, TouchdownOnly()).ProcessAsync(Ct);
        Assert.Equal(_now.AddMinutes(-30), flight.TouchDown);
    }
}
