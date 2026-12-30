extern alias web;
using Pair = web::Aero.Flight.Web.Services.Flights.LocalDateTimePair;

namespace Aero.Flight.Tests;

public class LocalDateTimePairTests
{
    private static readonly TimeZoneInfo _istanbul = TimeZoneInfo.CreateCustomTimeZone("t", TimeSpan.FromHours(3), "t", "t");
    private static readonly DateTime _flightDay = new(2026, 12, 30);

    [Fact]
    public void Time_only_gets_the_flight_date_in_airport_local_time()
    {
        var r = Pair.Resolve(null, new TimeSpan(0, 20, 0), _flightDay, _istanbul);

        Assert.Equal(Pair.Outcome.DateDefaulted, r.Outcome);
        Assert.Equal(_flightDay, r.Date);
        Assert.Equal(new DateTimeOffset(2026, 12, 29, 21, 20, 0, TimeSpan.Zero), r.Value);
    }

    [Fact]
    public void Time_much_earlier_than_schedule_still_gets_the_flight_date()
    {
        var r = Pair.Resolve(null, new TimeSpan(0, 20, 0), _flightDay, TimeZoneInfo.Utc);

        Assert.Equal(new DateTimeOffset(2026, 12, 30, 0, 20, 0, TimeSpan.Zero), r.Value);
    }

    [Fact]
    public void Both_parts_are_combined_unchanged()
    {
        var r = Pair.Resolve(new DateTime(2026, 12, 31), new TimeSpan(1, 5, 0), _flightDay, TimeZoneInfo.Utc);

        Assert.Equal(Pair.Outcome.Complete, r.Outcome);
        Assert.Equal(new DateTimeOffset(2026, 12, 31, 1, 5, 0, TimeSpan.Zero), r.Value);
    }

    [Fact]
    public void Date_without_time_is_reported_and_not_combined()
    {
        var r = Pair.Resolve(new DateTime(2026, 12, 30), null, _flightDay, TimeZoneInfo.Utc);

        Assert.Equal(Pair.Outcome.TimeMissing, r.Outcome);
        Assert.Null(r.Value);
    }

    [Fact]
    public void Cleared_pair_is_empty()
    {
        var r = Pair.Resolve(null, null, _flightDay, TimeZoneInfo.Utc);

        Assert.Equal(Pair.Outcome.Empty, r.Outcome);
        Assert.Null(r.Value);
    }
}
