using Aero.Shared.Contracts.Responses;
using Aero.Flight.Web.Services.Flights;

namespace Aero.Flight.Web.Endpoints.Flights;

public static class FlightCsvDownloadEndpoints
{
    public static IEndpointRouteBuilder MapFlightCsvDownloadEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/flights/export.csv", async (HttpContext ctx, IFlightsClient flights, CancellationToken ct) =>
            await Download(flights, "export", ctx.Request.QueryString.Value?.TrimStart('?'),
                ExportFileName(ctx.Request.Query["fromDate"], ctx.Request.Query["toDate"]), ct)).RequireAuthorization();

        app.MapGet("/flights/day-sheet.csv", async (DateOnly date, IFlightsClient flights, CancellationToken ct) =>
            await Download(flights, "export", $"fromDate={date:yyyy-MM-dd}&toDate={date:yyyy-MM-dd}&excludeCancelled=true",
                $"day-sheet_{date:yyyy-MM-dd}.csv", ct)).RequireAuthorization();

        app.MapGet("/flights/import-template.csv", async (IFlightsClient flights, CancellationToken ct) =>
            await Download(flights, "import-template", null, "flights-template.csv", ct)).RequireAuthorization();

        return app;
    }

    // Both dates: flights_<from>_<to>.csv (as the API names it). Only one bound: flights_from_<date>.csv or flights_until_<date>.csv.
    // No bounds (the API then uses its default window, unknown here): flights.csv.
    public static string ExportFileName(string? fromDate, string? toDate)
    {
        DateOnly? from = DateOnly.TryParseExact(fromDate, "yyyy-MM-dd", out var f) ? f : null;
        DateOnly? to = DateOnly.TryParseExact(toDate, "yyyy-MM-dd", out var t) ? t : null;
        return (from, to) switch
        {
            ({ } a, { } b) => $"flights_{a:yyyy-MM-dd}_{b:yyyy-MM-dd}.csv",
            ({ } a, null) => $"flights_from_{a:yyyy-MM-dd}.csv",
            (null, { } b) => $"flights_until_{b:yyyy-MM-dd}.csv",
            _ => "flights.csv",
        };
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
