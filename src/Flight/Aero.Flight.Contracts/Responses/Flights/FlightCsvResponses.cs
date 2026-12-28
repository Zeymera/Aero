namespace Aero.Flight.Contracts.Responses.Flights;

public sealed record FlightExportRow(
    string Direction,
    string AirlineCode,
    string FlightNumber,
    DateOnly FlightDate,
    DateTimeOffset Scheduled,
    DateTimeOffset? Estimated,
    DateTimeOffset? Actual,
    string OtherAirport,
    string? ViaAirport,
    string? Registration,
    string? AircraftType,
    string FlightType,
    string Status,
    string? Terminal,
    string? Gate,
    string? Belt,
    string? Counter,
    string? Stand,
    decimal? DelayMinutes,
    string? DelayCode,
    int? PaxTotal);

public sealed record FlightDaySheet(DateOnly Date, string TimeZone, IReadOnlyList<FlightExportRow> Rows);

public sealed record FlightCsvImportRowResult(int Row, string Status, string Message, long? FlightId, string? Flight);

public sealed record FlightCsvImportReport(
    bool DryRun,
    bool AllowErrors,
    bool Imported,
    int TotalRows,
    int OkRows,
    int ErrorRows,
    int CreatedRows,
    string Summary,
    IReadOnlyList<string> FileWarnings,
    IReadOnlyList<FlightCsvImportRowResult> Rows);
