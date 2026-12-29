using Aero.Flight.Application.OpsFlights.Commands;
using Aero.Flight.Application.OpsFlights.Queries;
using Aero.Flight.Application.OpsFlights.Validators;
using static Aero.Flight.Tests.FlightServices;

namespace Aero.Flight.Tests;

public class DepartureActualTests
{
    private static readonly DateTimeOffset _std = new(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void The_departure_actual_is_take_off_else_off_block_else_etd_else_std()
    {
        var etd = _std.AddMinutes(5);
        var offBlock = _std.AddMinutes(10);
        var takeOff = _std.AddMinutes(20);

        Assert.Equal(takeOff, FlightTimeRules.DepartureActual(_std, etd, offBlock, takeOff));
        Assert.Equal(takeOff, FlightTimeRules.DepartureActual(_std, null, null, takeOff));
        Assert.Equal(offBlock, FlightTimeRules.DepartureActual(_std, etd, offBlock, null));
        Assert.Equal(etd, FlightTimeRules.DepartureActual(_std, etd, null, null));
        Assert.Equal(_std, FlightTimeRules.DepartureActual(_std, null, null, null));
    }

    [Fact]
    public async Task The_detail_shows_the_calculated_departure_actual_and_follows_the_times()
    {
        await using var db = await ContextAsync(nameof(The_detail_shows_the_calculated_departure_actual_and_follows_the_times));
        var (_, flight) = await Creation(db).CreateDepartureAsync(new DepartureFlightCreationInput("TK", "101", _std, "LHR"), Ct);
        var handler = new GetDepartureFlightDetailQueryHandler(db);
        async Task<DateTimeOffset> ActualAsync() => (await handler.HandleAsync(new GetDepartureFlightDetailQuery(flight!.Id), Ct))!.ActualDeparture;

        Assert.Equal(_std, await ActualAsync());

        flight!.UpdateEtd(_std.AddMinutes(5));
        await db.SaveChangesAsync(Ct);
        Assert.Equal(_std.AddMinutes(5), await ActualAsync());

        flight.RecordOffBlock(_std.AddMinutes(10));
        await db.SaveChangesAsync(Ct);
        Assert.Equal(_std.AddMinutes(10), await ActualAsync());

        flight.RecordTakeOff(_std.AddMinutes(20));
        await db.SaveChangesAsync(Ct);
        Assert.Equal(_std.AddMinutes(20), await ActualAsync());
    }

    [Fact]
    public void A_departure_with_only_etd_or_std_never_blocks_the_rotation()
    {
        var sta = _std.AddMinutes(-60);
        var touchDown = _std.AddMinutes(30);

        Assert.Null(FlightTimeRules.Rotation(sta, touchDown, _std, FlightTimeRules.DepartureRecorded(null, null)));
        Assert.NotNull(FlightTimeRules.Rotation(sta, touchDown, _std, FlightTimeRules.DepartureRecorded(_std.AddMinutes(10), null)));
        Assert.NotNull(FlightTimeRules.Rotation(sta, touchDown, _std, FlightTimeRules.DepartureRecorded(_std.AddMinutes(10), _std.AddMinutes(20))));
        Assert.Null(FlightTimeRules.Rotation(sta, touchDown, _std, FlightTimeRules.DepartureRecorded(_std.AddMinutes(10), _std.AddMinutes(40))));
    }
}
