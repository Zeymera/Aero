using Aero.Fids.Domain.Flights;
using Aero.Fids.Domain.Settings;

namespace Aero.Fids.Web.Boards;

// A flight as list screens receive it: only the fields screens show. Empty fields are left out of the JSON
// (see AddJsonProtocol in Program.cs), so a flight without an estimate or names sends less still.
internal sealed record ScreenFlight(
    long FlightId,
    string FlightType,
    IReadOnlyList<FidsFlightDesignator> Designators,
    string Status,
    DateTimeOffset ScheduledTime,
    string ScheduledTimeLocal,
    DateTimeOffset? EstimatedTime,
    string? EstimatedTimeLocal,
    string? TerminalCode,
    string RouteAirportCode,
    string? RouteAirportName,
    string? RouteCountryName,
    string? AirlineName,
    IReadOnlyList<ScreenResource> Resources,
    FlightRemark? Remark,
    IReadOnlyList<FidsRouteAirport>? RouteAirports = null,
    string? ShownEstimatedTimeLocal = null);

// The counter class is set for counters only; a resource without one sends the same JSON as before.
internal sealed record ScreenResource(string Kind, string Code, string? Status, string? CounterClassCode = null, string? CounterClassDescription = null);

internal static class ScreenFlights
{
    public static ScreenFlight From(FidsFlight f, int limitMinutes = EstimatedTimeLimit.DefaultMinutes) => new(
        f.FlightId, f.FlightType, f.Designators, f.Status, f.ScheduledTime, f.ScheduledTimeLocal, f.EstimatedTime, f.EstimatedTimeLocal,
        f.TerminalCode, f.RouteAirportCode, f.RouteAirportName, f.RouteCountryName, f.AirlineName,
        [.. f.Resources.Select(r => new ScreenResource(r.Kind, r.Code, r.Status, r.CounterClassCode, r.CounterClassDescription))],
        FlightRemarks.ForList(f, limitMinutes), ScreenFlights.RotatingAirports(f), ShownEstimate.LocalText(f, limitMinutes));

    // Only a route with more than one airport is sent: a direct flight is the same message as before.
    public static IReadOnlyList<FidsRouteAirport>? RotatingAirports(FidsFlight f) =>
        f.RouteAirports is { Count: > 1 } airports ? airports : null;

    public static IReadOnlyList<ScreenFlight> From(IReadOnlyList<FidsFlight> flights, int limitMinutes = EstimatedTimeLimit.DefaultMinutes) =>
        [.. flights.Select(f => From(f, limitMinutes))];
}
