using Aero.Flight.Application.OpsFlights.Commands;
using Aero.Flight.Application.OpsFlights.Validators;
using Aero.Flight.Contracts.Inbound;
using Aero.Flight.Contracts.Requests.Flights;
using Aero.Flight.Domain.Ops;
using static Aero.Flight.Tests.FlightServices;

namespace Aero.Flight.Tests;

public class FlightTimeRulesTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset _past = _now.AddHours(-5);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Arrival_on_block_before_touchdown_is_refused()
        => Assert.Single(FlightTimeRules.Arrival(_past.AddMinutes(10), _past, _now));

    [Fact]
    public void Departure_times_must_follow_off_block_atd_take_off()
    {
        Assert.Empty(FlightTimeRules.Departure(_past, _past.AddMinutes(5), _past.AddMinutes(10), _now));
        Assert.Single(FlightTimeRules.Departure(_past.AddMinutes(5), _past, null, _now));
        Assert.Single(FlightTimeRules.Departure(null, _past.AddMinutes(5), _past, _now));
    }

    [Fact]
    public void Actual_times_in_the_future_are_refused_with_a_small_tolerance()
    {
        Assert.Empty(FlightTimeRules.Arrival(_now.AddMinutes(4), null, _now));
        Assert.Single(FlightTimeRules.Arrival(_now.AddMinutes(6), null, _now));
        Assert.Single(FlightTimeRules.Departure(null, _now.AddHours(1), null, _now));
    }

    [Fact]
    public void Arrival_on_block_or_touchdown_stand_alone()
    {
        Assert.Empty(FlightTimeRules.Arrival(null, _past, _now));
        Assert.Empty(FlightTimeRules.Arrival(_past, null, _now));
        Assert.Empty(FlightTimeRules.Arrival(null, null, _now));
        Assert.Empty(FlightTimeRules.Arrival(_past, _past.AddMinutes(5), _now));
    }

    [Fact]
    public void Departure_take_off_needs_the_actual_departure_time()
    {
        Assert.Equal([FlightTimeRules.AtdRequired], FlightTimeRules.Departure(null, null, _past, _now));
        Assert.Empty(FlightTimeRules.Departure(_past, null, null, _now));
    }

    [Fact]
    public void The_arrival_validator_accepts_on_block_without_ata()
    {
        var request = new UpdateArrivalFlightRequest(_past, "LHR", "J", "TK 100", "SKD", OnBlock: _past);

        Assert.True(new UpdateArrivalFlightRequestValidator(new FixedClock(_now)).Validate(request).IsValid);
    }

    [Fact]
    public async Task An_inbound_on_block_without_ata_is_applied()
    {
        await using var db = await ContextAsync(nameof(An_inbound_on_block_without_ata_is_applied));
        var (_, flight) = await Creation(db).CreateArrivalAsync(new ArrivalFlightCreationInput("TK", "100", _past, "LHR"), Ct);

        await Update(db).PatchArrivalAsync(flight!, new ArrivalFlightUpdated("TK 100", _past, OnBlock: _past.AddMinutes(5), PaxTotal: 80), Ct);

        Assert.Equal(_past.AddMinutes(5), flight!.OnBlock);
        Assert.Equal(80, flight.LoadInfo.PaxTotal);
    }

    [Fact]
    public void Rotation_needs_the_departure_after_the_arrival()
    {
        Assert.Null(FlightTimeRules.Rotation(_past, _past.AddMinutes(3), _past.AddHours(1), _past.AddHours(1), null));
        Assert.NotNull(FlightTimeRules.Rotation(_past, null, _past, null, null));
        Assert.NotNull(FlightTimeRules.Rotation(_past, _past.AddHours(2), _past.AddHours(3), _past.AddHours(1), null));
        Assert.NotNull(FlightTimeRules.Rotation(_past, _past.AddHours(2), _past.AddHours(3), null, _past.AddHours(1)));
        Assert.Null(FlightTimeRules.Rotation(_past, null, _past.AddHours(1), _past.AddMinutes(-30), null));
    }

    [Fact]
    public void The_arrival_actual_is_on_block_else_touchdown_else_eta_else_sta()
    {
        var sta = _past;
        var eta = _past.AddMinutes(5);
        var touchDown = _past.AddMinutes(8);
        var onBlock = _past.AddMinutes(15);

        Assert.Equal(onBlock, FlightTimeRules.ArrivalActual(sta, eta, touchDown, onBlock));
        Assert.Equal(touchDown, FlightTimeRules.ArrivalActual(sta, eta, touchDown, null));
        Assert.Equal(eta, FlightTimeRules.ArrivalActual(sta, eta, null, null));
        Assert.Equal(sta, FlightTimeRules.ArrivalActual(sta, null, null, null));
        Assert.Equal(onBlock, FlightTimeRules.ArrivalActual(sta, null, null, onBlock));
    }

    [Fact]
    public void The_validators_report_the_broken_time_rule()
    {
        var clock = new FixedClock(_now);
        var arrival = new UpdateArrivalFlightRequest(_past, "LHR", "J", "TK 100", "SKD", TouchDown: _past.AddMinutes(10), OnBlock: _past);
        var departure = new UpdateDepartureFlightRequest(_past, "LHR", "J", "TK 101", "SKD", Atd: _past.AddMinutes(10), TakeOff: _past);

        Assert.False(new UpdateArrivalFlightRequestValidator(clock).Validate(arrival).IsValid);
        Assert.False(new UpdateDepartureFlightRequestValidator(clock).Validate(departure).IsValid);
    }

    [Fact]
    public void A_future_touchdown_is_reported_on_the_touchdown_field()
    {
        var request = new UpdateArrivalFlightRequest(_past, "LHR", "J", "TK 100", "SKD", TouchDown: _now.AddHours(1));

        var failure = Assert.Single(new UpdateArrivalFlightRequestValidator(new FixedClock(_now)).Validate(request).Errors);

        Assert.Equal(nameof(UpdateArrivalFlightRequest.TouchDown), failure.PropertyName);
    }

    [Fact]
    public void An_on_block_before_touchdown_is_reported_on_the_on_block_field()
    {
        var request = new UpdateArrivalFlightRequest(_past, "LHR", "J", "TK 100", "SKD", TouchDown: _past.AddMinutes(10), OnBlock: _past);

        var failure = Assert.Single(new UpdateArrivalFlightRequestValidator(new FixedClock(_now)).Validate(request).Errors);

        Assert.Equal(nameof(UpdateArrivalFlightRequest.OnBlock), failure.PropertyName);
    }

    [Fact]
    public async Task A_replace_with_a_touchdown_records_it_and_the_calculated_actual_follows()
    {
        await using var db = await ContextAsync(nameof(A_replace_with_a_touchdown_records_it_and_the_calculated_actual_follows));
        var (_, flight) = await Creation(db).CreateArrivalAsync(new ArrivalFlightCreationInput("TK", "100", _past, "LHR"), Ct);
        var touchDown = _past.AddMinutes(12);

        await Update(db).ReplaceArrivalAsync(flight!.Id, new UpdateArrivalFlightRequest(_past, "LHR", "J", "TK 100", "SKD", TouchDown: touchDown), Ct);

        Assert.Equal(touchDown, flight.TouchDown);
        Assert.Equal(touchDown, FlightTimeRules.ArrivalActual(flight.Sta, flight.Eta, flight.TouchDown, flight.OnBlock));
    }

    [Fact]
    public async Task Moving_a_departure_before_its_linked_arrival_is_refused()
    {
        await using var db = await ContextAsync(nameof(Moving_a_departure_before_its_linked_arrival_is_refused));
        var arrival = ArrivalFlight.Create("TK", "TK 100", _past, "LHR", "I");
        arrival.SetFlightDate(new DateOnly(2026, 12, 10));
        var departure = DepartureFlight.Create("TK", "TK 101", _past.AddHours(2), "LHR", "I");
        departure.SetFlightDate(new DateOnly(2026, 12, 10));
        db.AddRange(arrival, departure);
        await db.SaveChangesAsync(Ct);
        arrival.LinkDepartureFlight(departure.Id);
        departure.LinkArrivalFlight(arrival.Id);
        await db.SaveChangesAsync(Ct);

        var result = await Update(db).ReplaceDepartureAsync(departure.Id,
            new UpdateDepartureFlightRequest(_past.AddHours(-1), "LHR", "J", "TK 101", "SKD"), Ct);

        Assert.Equal(UpdateFlightOutcome.InvalidTimes, result.Outcome);
        Assert.Equal(_past.AddHours(2), departure.Std);
    }

    [Fact]
    public async Task An_inbound_update_with_impossible_times_keeps_the_other_fields()
    {
        await using var db = await ContextAsync(nameof(An_inbound_update_with_impossible_times_keeps_the_other_fields));
        var (_, flight) = await Creation(db).CreateDepartureAsync(new DepartureFlightCreationInput("TK", "101", _past, "LHR"), Ct);
        flight!.RecordTakeOff(_past.AddMinutes(10));
        await db.SaveChangesAsync(Ct);

        await Update(db).PatchDepartureAsync(flight, new DepartureFlightUpdated("TK 101", _past, Atd: _past.AddMinutes(30), PaxTotal: 50), Ct);

        Assert.Null(flight.Atd);
        Assert.Equal(50, flight.LoadInfo.PaxTotal);
    }

    [Fact]
    public async Task An_inbound_pax_total_keeps_the_other_counts()
    {
        await using var db = await ContextAsync(nameof(An_inbound_pax_total_keeps_the_other_counts));
        var (_, flight) = await Creation(db).CreateArrivalAsync(new ArrivalFlightCreationInput("TK", "100", _past, "LHR"), Ct);
        flight!.UpdatePaxCounts(100, 5, 2, 60, 30, 10, 6, 2);
        await db.SaveChangesAsync(Ct);

        await Update(db).PatchArrivalAsync(flight, new ArrivalFlightUpdated("TK 100", _past, PaxTotal: 120), Ct);

        Assert.Equal((120, 5, 2, 6), (flight.LoadInfo.PaxTotal, flight.LoadInfo.PaxTransit, flight.LoadInfo.PaxAssistanceRequired, flight.LoadInfo.CrewNumber));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
