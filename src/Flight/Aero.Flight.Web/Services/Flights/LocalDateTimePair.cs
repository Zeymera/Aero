using Aero.Shared.Application.Managers;

namespace Aero.Flight.Web.Services.Flights;

internal static class LocalDateTimePair
{
    public enum Outcome { Empty, Complete, DateDefaulted, TimeMissing }

    public readonly record struct Result(Outcome Outcome, DateTime? Date, DateTimeOffset? Value);

    public static Result Resolve(DateTime? date, TimeSpan? time, DateTime defaultDate, TimeZoneInfo timeZone, DateTimeOffset? notAfter = null)
    {
        if (date is null && time is null)
            return new Result(Outcome.Empty, null, null);

        if (time is not { } t)
            return new Result(Outcome.TimeMissing, date, null);

        var day = date?.Date ?? DefaultDay(t, defaultDate, timeZone, notAfter);
        var outcome = date is null ? Outcome.DateDefaulted : Outcome.Complete;
        return new Result(outcome, day, TimeZoneManager.ToUtcOffset(day + t, timeZone));
    }

    // An actual time is never in the future: when the flight date would put a time-only entry after notAfter, the closest earlier day is used.
    public static DateTime DefaultDay(TimeSpan time, DateTime flightDay, TimeZoneInfo timeZone, DateTimeOffset? notAfter)
    {
        var day = flightDay.Date;
        if (notAfter is not { } limit)
            return day;

        var today = TimeZoneManager.ToLocal(limit, timeZone).Date;
        if (day > today)
            day = today;
        if (TimeZoneManager.ToUtcOffset(day + time, timeZone) > limit)
            day = day.AddDays(-1);
        return day;
    }
}
