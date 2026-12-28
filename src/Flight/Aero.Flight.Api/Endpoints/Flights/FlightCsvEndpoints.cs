using Aero.Flight.Application.OpsFlights.Csv;
using Aero.Flight.Contracts.Responses.Flights;
using Aero.Flight.Domain.Identity;
using Aero.Shared.Application;
using Aero.Shared.WebUtilities;

namespace Aero.Flight.Api.Endpoints.Flights;

public static class FlightCsvEndpoints
{
    private const string _csvContentType = "text/csv; charset=utf-8";

    public static IEndpointRouteBuilder MapFlightCsvEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/flights")
            .WithTags("Flights CSV")
            .RequireAuthorization(FlightPermissions.FlightView);

        group.MapGet("/export", async (
            DateOnly? fromDate,
            DateOnly? toDate,
            string[]? direction,
            string? airlineCode,
            string? search,
            string[]? terminalCode,
            string[]? countryType,
            string[]? statuses,
            string[]? flightType,
            string? delimiter,
            bool? excludeCancelled,
            IQueryHandler<GetFlightExportQuery, FlightExport> handler,
            CancellationToken ct) =>
        {
            var export = await handler.HandleAsync(
                new GetFlightExportQuery(fromDate, toDate, Directions(direction), airlineCode, search, terminalCode, countryType, statuses, flightType, excludeCancelled ?? false), ct);
            var bytes = FlightExportCsv.ToBytes(export.Rows, CsvWriter.ParseDelimiter(delimiter));
            return Results.File(bytes, _csvContentType, $"flights_{export.From:yyyy-MM-dd}_{export.To:yyyy-MM-dd}.csv");
        });

        group.MapGet("/day-sheet", async (
            DateOnly date,
            IQueryHandler<GetFlightExportQuery, FlightExport> handler,
            HttpContext ctx,
            CancellationToken ct) =>
        {
            var export = await handler.HandleAsync(new GetFlightExportQuery(date, date, ExcludeCancelled: true), ct);
            return ApiResult.Ok(ctx, new FlightDaySheet(date, export.TimeZone, export.Rows));
        });

        group.MapGet("/import-template", () =>
        {
            var example = DateTime.UtcNow.AddDays(1).ToString("yyyy-MM-dd");
            var bytes = CsvWriter.ToBytes(
            [
                FlightCsvColumns.Template,
                ["A", "TK", "TK 1234", $"{example} 14:35", "IST"],
            ], CsvWriter.Comma);
            return Results.File(bytes, _csvContentType, "flights-template.csv");
        }).RequireAuthorization(FlightPermissions.FlightCreate);

        group.MapPost("/import", async (
            IFormFile file,
            bool? dryRun,
            bool? allowErrors,
            IFlightCsvImportService importer,
            HttpContext ctx,
            CancellationToken ct) =>
        {
            if (file.Length > CsvReader.MaxBytes)
                return ApiResult.BadRequest(ctx, "CSV_TOO_LARGE", $"The file is larger than {CsvReader.MaxBytes / 1024} KB.");

            using var stream = new MemoryStream();
            await file.CopyToAsync(stream, ct);

            var result = await importer.ImportAsync(stream.ToArray(), dryRun ?? true, allowErrors ?? false, ct);
            return result.Report is { } report
                ? ApiResult.Ok(ctx, report)
                : ApiResult.BadRequest(ctx, result.ErrorCode!, result.ErrorMessage!);
        }).RequireAuthorization(FlightPermissions.FlightCreate).DisableAntiforgery();

        return app;
    }

    private static string[]? Directions(string[]? direction) => direction?.Select(d => d.Trim().ToUpperInvariant() switch
    {
        "A" or "ARR" => "Arrival",
        "D" or "DEP" => "Departure",
        _ => d,
    }).ToArray();
}
