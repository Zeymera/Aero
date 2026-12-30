using Aero.Fids.Application;
using Aero.Fids.Domain.Flights;

namespace Aero.Fids.Web.Pages.Admin;

// One line of the admin Flights page. The flight numbers are shown as received: the number carries its own code part
// ("TK 2563", "Y 75201"), so the airline code is never put in front of it. The airline code is a column of its own.
internal sealed record FlightRow(
    string Direction, string AirlineCode, string Flight, string CodeShares, string Airline, string Route, string Status,
    string Scheduled, string Estimated, string Terminal, string Resources, string CounterClasses)
{
    // The text the quick filter searches: every column.
    public string Text => string.Join(' ', Direction, AirlineCode, Flight, CodeShares, Airline, Route, Status, Scheduled, Estimated, Terminal, Resources, CounterClasses);

    public static FlightRow From(FidsFlight f, string zone)
    {
        var main = f.Designators.Count > 0 ? f.Designators[0] : null;
        var route = f.RouteAirports is { Count: > 0 } airports
            ? string.Join(" → ", airports.Select(a => a.Name is null ? a.Code : $"{a.Code} {a.Name}"))
            : f.RouteAirportName is null ? f.RouteAirportCode : $"{f.RouteAirportCode} {f.RouteAirportName}";
        return new(
            f.FlightType,
            main?.AirlineCode ?? "",
            main?.FlightNumber ?? "",
            string.Join(", ", f.Designators.Skip(1).Select(d => d.FlightNumber)),
            f.AirlineName ?? main?.AirlineCode ?? "",
            route,
            f.Status,
            TenantLocalTime.FormatDateTime(f.ScheduledTime, zone),
            f.EstimatedTime is { } estimated ? TenantLocalTime.FormatDateTime(estimated, zone) : "",
            f.TerminalCode ?? "",
            string.Join(", ", f.Resources.Select(r => r.Code)),
            // Counters with their class, e.g. "11 Business, 12 Normal"; a code the list does not know is shown as sent.
            string.Join(", ", f.Resources.Where(r => r.Kind == ResourceKinds.Counter && r.CounterClassCode is not null)
                .Select(r => $"{r.Code} {r.CounterClassDescription ?? r.CounterClassCode}")));
    }

    // The flight number filter finds a flight (or one of its code shares) by the number as shown, with or without spaces
    // ("TK2563" finds "TK 2563"), and by the old glued form, airline code and number ("TYAY75201").
    public static bool MatchesFlightNumber(FidsFlight f, string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) return true;
        var wanted = WithoutSpaces(filter);
        return f.Designators.Any(d =>
            WithoutSpaces(d.FlightNumber).Contains(wanted, StringComparison.OrdinalIgnoreCase)
            || WithoutSpaces(d.AirlineCode + d.FlightNumber).Contains(wanted, StringComparison.OrdinalIgnoreCase));
    }

    public static bool MatchesAirline(FidsFlight f, string? filter) =>
        string.IsNullOrWhiteSpace(filter) || f.Designators.Any(d =>
            d.AirlineCode.Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase)
            || d.AirlineName?.Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase) == true);

    // The quick filter, over every column of the row.
    public bool MatchesSearch(string? search) =>
        string.IsNullOrWhiteSpace(search) || Text.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string WithoutSpaces(string value) => string.Concat(value.Where(c => !char.IsWhiteSpace(c)));
}
