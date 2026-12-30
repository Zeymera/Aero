using Aero.Fids.Application.AirlineLogos;
using Aero.Fids.Application.FieldMappings;
using Aero.Fids.Application.Flights;
using Aero.Fids.Domain.Boards;
using Aero.Fids.Domain.Flights;
using Aero.Fids.Domain.Settings;
using Aero.Fids.Web.Boards;
using Aero.Shared.Domain;

namespace Aero.Fids.Web.Endpoints.Boards;

public static class BoardEndpoints
{
    public static IEndpointRouteBuilder MapBoardEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapHub<BoardHub>("/hubs/board");

        return app;
    }

    internal static async Task<object> BuildBoardAsync(
        string tenant, string type, string? resourceCode, IFlightBoardStore store, IFlightBoardBootstrapper bootstrapper,
        IFieldMappingRegistry fieldMappings, CancellationToken ct, IAirlineLogoDirectory? airlineLogos = null, int limitMinutes = EstimatedTimeLimit.DefaultMinutes)
    {
        // The counter and gate logo entries, read once for the whole data set.
        var logos = airlineLogos is null || type is not (DisplayClientTypes.Counter or DisplayClientTypes.Gate) ? null : await airlineLogos.GetAsync(tenant, ct);

        switch (type)
        {
            case DisplayClientTypes.DepartureFlightList:
                await bootstrapper.EnsureBootstrappedAsync(tenant, FlightTypes.Departure, ct);
                return ScreenFlights.From(store.GetBoard(tenant, FlightTypes.Departure), limitMinutes);

            case DisplayClientTypes.ArrivalFlightList:
                await bootstrapper.EnsureBootstrappedAsync(tenant, FlightTypes.Arrival, ct);
                return ScreenFlights.From(store.GetBoard(tenant, FlightTypes.Arrival), limitMinutes);

            case DisplayClientTypes.FullFlightList:
                await bootstrapper.EnsureBootstrappedAsync(tenant, FlightTypes.Arrival, ct);
                await bootstrapper.EnsureBootstrappedAsync(tenant, FlightTypes.Departure, ct);
                return ScreenFlights.From(store.GetAll(tenant), limitMinutes);

            case DisplayClientTypes.Gate:
                {
                    await bootstrapper.EnsureBootstrappedAsync(tenant, FlightTypes.Arrival, ct);
                    await bootstrapper.EnsureBootstrappedAsync(tenant, FlightTypes.Departure, ct);
                    var mapper = await fieldMappings.GetMapperAsync(tenant, ct);
                    bool isShown(string t, string? s) => mapper.IsResourceShown(ResourceKinds.Gate, t, s);
                    return resourceCode is null
                        ? ResourceDatasetProjector.ProjectOverview(ResourceKinds.Gate, store.GetAll(tenant), isShown, limitMinutes)
                        : ResourceDatasetProjector.ProjectForCode(ResourceKinds.Gate, resourceCode, store.GetAll(tenant), isShown, logos, limitMinutes);
                }

            case DisplayClientTypes.Spot:
                {
                    await bootstrapper.EnsureBootstrappedAsync(tenant, FlightTypes.Arrival, ct);
                    await bootstrapper.EnsureBootstrappedAsync(tenant, FlightTypes.Departure, ct);
                    var mapper = await fieldMappings.GetMapperAsync(tenant, ct);
                    bool isShown(string t, string? s) => mapper.IsResourceShown(ResourceKinds.Spot, t, s);
                    return resourceCode is null
                        ? ResourceDatasetProjector.ProjectOverview(ResourceKinds.Spot, store.GetAll(tenant), isShown, limitMinutes)
                        : ResourceDatasetProjector.ProjectForCode(ResourceKinds.Spot, resourceCode, store.GetAll(tenant), isShown, null, limitMinutes);
                }

            // Counters only ever come from departure flights (see FlightFieldMapper).
            case DisplayClientTypes.Counter:
                {
                    await bootstrapper.EnsureBootstrappedAsync(tenant, FlightTypes.Departure, ct);
                    var mapper = await fieldMappings.GetMapperAsync(tenant, ct);
                    bool isShown(string t, string? s) => mapper.IsResourceShown(ResourceKinds.Counter, t, s);
                    var flights = store.GetBoard(tenant, FlightTypes.Departure);
                    return resourceCode is null
                        ? ResourceDatasetProjector.ProjectOverview(ResourceKinds.Counter, flights, isShown, limitMinutes)
                        : ResourceDatasetProjector.ProjectForCode(ResourceKinds.Counter, resourceCode, flights, isShown, logos, limitMinutes);
                }

            case DisplayClientTypes.ArrivalBelt:
                {
                    await bootstrapper.EnsureBootstrappedAsync(tenant, FlightTypes.Arrival, ct);
                    var mapper = await fieldMappings.GetMapperAsync(tenant, ct);
                    bool isShown(string t, string? s) => mapper.IsResourceShown(ResourceKinds.Belt, t, s);
                    var flights = store.GetBoard(tenant, FlightTypes.Arrival);
                    return resourceCode is null
                        ? ResourceDatasetProjector.ProjectOverview(ResourceKinds.Belt, flights, isShown, limitMinutes)
                        : ResourceDatasetProjector.ProjectForCode(ResourceKinds.Belt, resourceCode, flights, isShown, null, limitMinutes);
                }

            case DisplayClientTypes.DepartureBelt:
                {
                    await bootstrapper.EnsureBootstrappedAsync(tenant, FlightTypes.Departure, ct);
                    var mapper = await fieldMappings.GetMapperAsync(tenant, ct);
                    bool isShown(string t, string? s) => mapper.IsResourceShown(ResourceKinds.Belt, t, s);
                    var flights = store.GetBoard(tenant, FlightTypes.Departure);
                    return resourceCode is null
                        ? ResourceDatasetProjector.ProjectOverview(ResourceKinds.Belt, flights, isShown, limitMinutes)
                        : ResourceDatasetProjector.ProjectForCode(ResourceKinds.Belt, resourceCode, flights, isShown, null, limitMinutes);
                }

            default:
                return Array.Empty<object>();
        }
    }
}
