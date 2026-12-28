using Aero.Fids.Application.FlightTypeMappings;
using Aero.Fids.Domain;

namespace Aero.Fids.Web.Endpoints.FlightTypeMappings;

public sealed record FlightTypeMappingRequest(bool Requested, string? Name = null, string? Category = null);

public static class FlightTypeMappingEndpoints
{
    public static IEndpointRouteBuilder MapFlightTypeMappingEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/flight-type-mappings").RequireAuthorization(policy => policy.RequireRole(Domain.Identities.FidsRoles.Admin));

        group.MapGet("/", async (IFlightTypeMappingService service, CancellationToken ct) =>
            Results.Ok(await service.ListAsync(ct)));

        group.MapPut("/{code}", async (string code, FlightTypeMappingRequest request, IFlightTypeMappingService service, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.SetAsync(code, request.Name, request.Category, request.Requested, ct));
            }
            catch (FidsValidationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        // Back to the default: requested when the category is P.
        group.MapDelete("/{code}", async (string code, IFlightTypeMappingService service, CancellationToken ct) =>
            await service.DeleteAsync(code, ct)
                ? Results.NoContent()
                : Results.NotFound(new { error = $"No flight type mapping is saved for {code}." }));

        return app;
    }
}
