using Aero.Shared.Contracts.Responses;
using Aero.Flight.Web.Services.Flights;

namespace Aero.Flight.Web.Endpoints.Flights;

public static class FlightCsvDownloadEndpoints
{
    public static IEndpointRouteBuilder MapFlightCsvDownloadEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/flights/export.csv", async (HttpContext ctx, IFlightsClient flights, CancellationToken ct) =>
            await Download(flights, "export", ctx.Request.QueryString.Value?.TrimStart('?'), "flights.csv", ct)).RequireAuthorization();

        app.MapGet("/flights/import-template.csv", async (IFlightsClient flights, CancellationToken ct) =>
            await Download(flights, "import-template", null, "flights-template.csv", ct)).RequireAuthorization();

        return app;
    }

    private static async Task<IResult> Download(IFlightsClient flights, string path, string? query, string fileName, CancellationToken ct)
    {
        try
        {
            var bytes = await flights.DownloadCsvAsync(path, query, ct);
            return Results.File(bytes, "text/csv; charset=utf-8", fileName);
        }
        catch (ApiException ex)
        {
            return Results.Text(ex.Message, statusCode: ex.StatusCode);
        }
    }
}
