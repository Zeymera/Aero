using System.Globalization;
using Aero.Scanner.Domain.Aggregates.Flights;
using Aero.TextMessageParser.Contracts.Responses;
using Microsoft.EntityFrameworkCore;

namespace Aero.Scanner.Application.TextMessages.Handlers;

/// <summary>
/// How an event of the parser finds its BRS flight. A message carries the departure date at the origin as IATA text (ddMMM, for
/// example 12NOV), and flights are matched on that text. It has no year, so dates are compared by day and month only.
/// </summary>
public static class FlightMatching
{
    // Arrivals have their own local date: the day before the departure date (date line) up to two days after it (long flights).
    private const int _daysBeforeDeparture = 1;
    private const int _daysAfterDeparture = 2;

    /// <summary>The departure flights of this airline and number that leave on the date of the message.</summary>
    public static IQueryable<DepartureFlight> Departing(this IQueryable<DepartureFlight> flights,
        string airlineCode, string flightNumber, string flightDate)
    {
        var number = FlightNumbers.Canonical(airlineCode, flightNumber);
        return flights.Where(f => f.AirlineCode == airlineCode && f.FlightNumber == number && f.FlightIataDate == flightDate);
    }

    /// <summary>
    /// Of the arrivals <see cref="ArrivingAsync"/> found, those on the configured number of days after the departure date. None when
    /// that arrival is not in the BRS: a neighbouring date is another day's flight. A date that cannot be compared is only taken for
    /// an offset of 0, where the text already says the same.
    /// </summary>
    public static IReadOnlyList<ArrivalFlight> DaysAfterDeparture(this IReadOnlyList<ArrivalFlight> arrivals, string departureDate, int days) =>
        [.. arrivals.Where(f => DaysBetween(departureDate, f.FlightIataDate) is { } offset ? offset == days : days == 0)];

    /// <summary>
    /// The arrival flights the inbound flight of the event can be, the best first: the arrival date nearest to the departure date,
    /// then the one whose origin or previous airport is the inbound origin, then the later date.
    /// </summary>
    public static async Task<IReadOnlyList<ArrivalFlight>> ArrivingAsync(this IQueryable<ArrivalFlight> flights,
        ArrivalBaggageEventResponse e, CancellationToken ct)
    {
        var number = FlightNumbers.Canonical(e.AirlineCode, e.FlightNumber);
        flights = flights.Where(f => f.AirlineCode == e.AirlineCode && f.FlightNumber == number);
        var dates = Window(e.FlightDate);
        flights = flights.Where(f => dates.Contains(f.FlightIataDate));

        var found = await flights.ToListAsync(ct);
        return [.. found
            .OrderBy(f => Math.Abs(DaysBetween(e.FlightDate, f.FlightIataDate) ?? 0))
            .ThenByDescending(f => IsFrom(f, e.Origin))
            .ThenByDescending(f => DaysBetween(e.FlightDate, f.FlightIataDate) ?? 0)];
    }

    private static string[] Window(string flightDate)
    {
        if (Parse(flightDate) is not { } day)
            return [flightDate];
        return [.. Enumerable.Range(-_daysBeforeDeparture, _daysBeforeDeparture + _daysAfterDeparture + 1)
            .Select(offset => day.AddDays(offset).ToString("ddMMM", CultureInfo.InvariantCulture).ToUpperInvariant())];
    }

    // A leap year, so that 29FEB can be read; the year is not part of the text.
    private static DateOnly? Parse(string text) =>
        text.Length == 5 && DateOnly.TryParseExact(text + "2000", "ddMMMyyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : null;

    /// <summary>The days from one ddMMM date to another, the shorter way round the year; null when one cannot be read.</summary>
    private static int? DaysBetween(string from, string to)
    {
        if (Parse(from) is not { } a || Parse(to) is not { } b)
            return null;
        var days = b.DayNumber - a.DayNumber;
        return days < -183 ? days + 366 : days > 183 ? days - 366 : days;
    }

    private static bool IsFrom(ArrivalFlight flight, string? origin) =>
        !string.IsNullOrWhiteSpace(origin)
        && (string.Equals(flight.OriginAirport, origin, StringComparison.OrdinalIgnoreCase)
            || string.Equals(flight.PreviousAirport, origin, StringComparison.OrdinalIgnoreCase));
}
