using Microsoft.Extensions.Logging;

namespace Aero.Flight.Application.Scheduling;

internal static class ScheduleTime
{
    public static DateOnly LocalDate(DateTimeOffset now, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);

    public static int IsoDayOfWeek(DateOnly date) => ((int)date.DayOfWeek + 6) % 7 + 1;

    // A line that runs over midnight operates on the day before the flight date.
    public static DateOnly OperatingDate(DateOnly flightDate, bool isOverMidnight) =>
        isOverMidnight ? flightDate.AddDays(-1) : flightDate;

    // Template times are the local clock of the airport (the editor stores them with a +00:00 offset), so only the clock is used.
    // A gap time (spring forward) moves to the first valid minute after the gap; an ambiguous time (autumn) is the first, daylight, occurrence.
    public static DateTimeOffset FlightTime(DateOnly flightDate, DateTimeOffset template, TimeZoneInfo zone, ILogger? logger = null)
    {
        var local = flightDate.ToDateTime(TimeOnly.FromTimeSpan(template.TimeOfDay), DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            var valid = local;
            while (zone.IsInvalidTime(valid))
                valid = valid.AddMinutes(1);
            logger?.LogWarning("Seasonal template time {Local} does not exist in {Zone} (clock change); using {Valid}.", local, zone.Id, valid);
            local = valid;
        }

        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset);
    }
}
