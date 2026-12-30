using Aero.Fids.Application.AirlineLogos;
using Aero.Fids.Domain.Flights;
using Aero.Fids.Domain.Settings;

namespace Aero.Fids.Web.Boards;

internal static class ResourceDatasetProjector
{
    public static string EventNameFor(string kind) => kind switch
    {
        ResourceKinds.Gate => "gateUpdated",
        ResourceKinds.Belt => "beltUpdated",
        ResourceKinds.Counter => "counterUpdated",
        ResourceKinds.Spot => "spotUpdated",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown resource kind."),
    };

    public static IReadOnlyList<object> ProjectForCode(string kind, string code, IReadOnlyList<FidsFlight> flights, Func<string, string?, bool> isShown, AirlineLogoSnapshot? logos = null, int limitMinutes = EstimatedTimeLimit.DefaultMinutes) =>
        [.. flights.SelectMany(f => f.Resources
            .Where(r => string.Equals(r.Kind, kind, StringComparison.OrdinalIgnoreCase) && string.Equals(r.Code, code, StringComparison.OrdinalIgnoreCase) && isShown(f.FlightType, r.ExternalStatus))
            .Select(r => Project(f, kind, r, logos, limitMinutes)))];

    public static object? ProjectOne(FidsFlight? flight, string kind, string code, Func<string, string?, bool> isShown, AirlineLogoSnapshot? logos = null, int limitMinutes = EstimatedTimeLimit.DefaultMinutes)
    {
        var resource = flight?.Resources.FirstOrDefault(r =>
            string.Equals(r.Kind, kind, StringComparison.OrdinalIgnoreCase) && string.Equals(r.Code, code, StringComparison.OrdinalIgnoreCase));
        return resource is null || !isShown(flight!.FlightType, resource.ExternalStatus) ? null : Project(flight!, kind, resource, logos, limitMinutes);
    }

    public static IReadOnlyList<ResourceOverviewItem> ProjectOverview(string kind, IReadOnlyList<FidsFlight> flights, Func<string, string?, bool> isShown, int limitMinutes = EstimatedTimeLimit.DefaultMinutes)
    {
        var byCode = new Dictionary<string, (string? Status, List<ResourceOverviewFlight> Flights)>(StringComparer.OrdinalIgnoreCase);

        foreach (var flight in flights)
        {
            foreach (var resource in flight.Resources)
            {
                if (!string.Equals(resource.Kind, kind, StringComparison.OrdinalIgnoreCase) || !isShown(flight.FlightType, resource.ExternalStatus))
                    continue;

                if (!byCode.TryGetValue(resource.Code, out var entry))
                    entry = (null, []);

                entry.Flights.Add(new ResourceOverviewFlight(
                    flight.FlightId, flight.Designators, flight.Status,
                    flight.ScheduledTime, flight.ScheduledTimeLocal, flight.EstimatedTime, flight.EstimatedTimeLocal, ShownEstimate.LocalText(flight, limitMinutes)));
                byCode[resource.Code] = (entry.Status ?? resource.Status, entry.Flights);
            }
        }

        return [.. byCode
            .Select(kv => new ResourceOverviewItem(kv.Key, kv.Value.Status, kv.Value.Flights))
            .OrderBy(i => i.Code, StringComparer.OrdinalIgnoreCase)];
    }

    // The logo entry of the operating airline for a resource; the designs ask for the logo of a code share themselves.
    // The size name and what decides the purpose are here and nowhere else: a counter's purpose is its counter class, a gate's is the gate code.
    // Kinds without a rule (belts, spots) have no logo entry in their data set.
    internal static ResourceLogo? ResourceLogoOf(FidsFlight flight, string kind, FidsResource resource, AirlineLogoSnapshot? logos)
    {
        var (size, purpose) = kind switch
        {
            ResourceKinds.Counter => (AirlineLogoRules.Counter, resource.CounterClassCode),
            ResourceKinds.Gate => (AirlineLogoRules.Gate, resource.Code),
            _ => (null, null),
        };
        return size is null ? null : logos?.Find(flight.Designators.FirstOrDefault()?.AirlineCode, size, purpose);
    }

    private static object Project(FidsFlight flight, string kind, FidsResource resource, AirlineLogoSnapshot? logos, int limitMinutes) => kind switch
    {
        ResourceKinds.Gate => new GateDataSetItem(
            flight.FlightId, flight.FlightType, flight.Designators, flight.Status,
            flight.ScheduledTime, flight.ScheduledTimeLocal, flight.EstimatedTime, flight.EstimatedTimeLocal, resource.Code, resource.Status, flight.RouteAirportCode, flight.RouteAirportName, flight.RouteCountryName, flight.AirlineName, FlightRemarks.ForGate(flight, resource.Status, limitMinutes), ScreenFlights.RotatingAirports(flight),
            LogoPurpose: ResourceLogoOf(flight, kind, resource, logos)?.Purpose, LogoText: ResourceLogoOf(flight, kind, resource, logos)?.Text, LogoTexts: ResourceLogoOf(flight, kind, resource, logos)?.Texts, ShownEstimatedTimeLocal: ShownEstimate.LocalText(flight, limitMinutes)),
        ResourceKinds.Belt => new BeltDataSetItem(
            flight.FlightId, flight.FlightType, flight.Designators, flight.Status,
            flight.ScheduledTime, flight.ScheduledTimeLocal, flight.EstimatedTime, flight.EstimatedTimeLocal, resource.Code, resource.Status, flight.RouteAirportCode, flight.RouteAirportName, flight.RouteCountryName, flight.AirlineName, FlightRemarks.ForBelt(flight, resource.Status, limitMinutes), ScreenFlights.RotatingAirports(flight), ShownEstimatedTimeLocal: ShownEstimate.LocalText(flight, limitMinutes)),
        ResourceKinds.Counter => new CounterDataSetItem(
            flight.FlightId, flight.FlightType, flight.Designators, flight.Status,
            flight.ScheduledTime, flight.ScheduledTimeLocal, flight.EstimatedTime, flight.EstimatedTimeLocal, resource.Code, resource.Status, resource.DisplayCode, flight.RouteAirportCode, flight.RouteAirportName, flight.RouteCountryName, flight.AirlineName, ScreenFlights.RotatingAirports(flight), resource.CounterClassCode, resource.CounterClassDescription,
            LogoPurpose: ResourceLogoOf(flight, kind, resource, logos)?.Purpose, LogoText: ResourceLogoOf(flight, kind, resource, logos)?.Text, LogoTexts: ResourceLogoOf(flight, kind, resource, logos)?.Texts, ShownEstimatedTimeLocal: ShownEstimate.LocalText(flight, limitMinutes)),
        ResourceKinds.Spot => new SpotDataSetItem(
            flight.FlightId, flight.FlightType, flight.Designators, flight.Status,
            flight.ScheduledTime, flight.ScheduledTimeLocal, flight.EstimatedTime, flight.EstimatedTimeLocal, resource.Code, resource.Status, flight.RouteAirportCode, flight.RouteAirportName, flight.RouteCountryName, flight.AirlineName, RouteAirports: ScreenFlights.RotatingAirports(flight), ShownEstimatedTimeLocal: ShownEstimate.LocalText(flight, limitMinutes)),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown resource kind."),
    };
}
