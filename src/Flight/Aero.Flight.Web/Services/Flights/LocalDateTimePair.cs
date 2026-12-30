using Aero.Shared.Application.Managers;

namespace Aero.Flight.Web.Services.Flights;

internal static class LocalDateTimePair
{
    public enum Outcome { Empty, Complete, DateDefaulted, TimeMissing }

    public readonly record struct Result(Outcome Outcome, DateTime? Date, DateTimeOffset? Value);

    public static Result Resolve(DateTime? date, TimeSpan? time, DateTime defaultDate, TimeZoneInfo timeZone)
    {
        if (date is null && time is null)
            return new Result(Outcome.Empty, null, null);

        if (time is not { } t)
            return new Result(Outcome.TimeMissing, date, null);

        var day = (date ?? defaultDate).Date;
        var outcome = date is null ? Outcome.DateDefaulted : Outcome.Complete;
        return new Result(outcome, day, TimeZoneManager.ToUtcOffset(day + t, timeZone));
    }
}
