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

    // Istanbul is UTC+3 here. Now is 31 Dec 08:40 UTC = 11:40 at the airport.
    private static readonly DateTimeOffset _now = new(2026, 12, 31, 8, 40, 0, TimeSpan.Zero);

    [Fact]
    public void Flight_date_after_today_gives_today_for_an_earlier_time()
    {
        var r = Pair.Resolve(null, new TimeSpan(11, 25, 0), new DateTime(2027, 1, 1), _istanbul, _now);

        Assert.Equal(new DateTime(2026, 12, 31), r.Date);
        Assert.Equal(new DateTimeOffset(2026, 12, 31, 8, 25, 0, TimeSpan.Zero), r.Value);
        Assert.True(r.Value <= _now);
    }

    [Fact]
    public void Airport_date_not_the_utc_date_decides_today()
    {
        // 31 Dec 21:30 UTC is already 1 Jan 00:30 at the airport.
        var now = new DateTimeOffset(2026, 12, 31, 21, 30, 0, TimeSpan.Zero);

        var r = Pair.Resolve(null, new TimeSpan(0, 10, 0), new DateTime(2027, 1, 1), _istanbul, now);

        Assert.Equal(new DateTime(2027, 1, 1), r.Date);
        Assert.Equal(new DateTimeOffset(2026, 12, 31, 21, 10, 0, TimeSpan.Zero), r.Value);
    }

    [Fact]
    public void Time_later_than_now_on_the_flight_date_falls_back_to_the_day_before()
    {
        var r = Pair.Resolve(null, new TimeSpan(23, 50, 0), new DateTime(2026, 12, 31), _istanbul, _now);

        Assert.Equal(new DateTime(2026, 12, 30), r.Date);
        Assert.True(r.Value <= _now);
    }

    [Fact]
    public void Past_flight_date_is_kept()
    {
        var r = Pair.Resolve(null, new TimeSpan(23, 50, 0), new DateTime(2026, 12, 29), _istanbul, _now);

        Assert.Equal(new DateTime(2026, 12, 29), r.Date);
    }

    [Fact]
    public void An_entered_date_is_never_changed()
    {
        var r = Pair.Resolve(new DateTime(2027, 1, 1), new TimeSpan(11, 25, 0), _flightDay, _istanbul, _now);

        Assert.Equal(Pair.Outcome.Complete, r.Outcome);
        Assert.Equal(new DateTimeOffset(2027, 1, 1, 8, 25, 0, TimeSpan.Zero), r.Value);
    }

    [Fact]
    public void Without_a_limit_the_flight_date_is_used()
    {
        var r = Pair.Resolve(null, new TimeSpan(11, 25, 0), new DateTime(2027, 1, 1), _istanbul);

        Assert.Equal(new DateTime(2027, 1, 1), r.Date);
    }
}
