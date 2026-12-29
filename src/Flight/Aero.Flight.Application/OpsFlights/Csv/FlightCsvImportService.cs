using Aero.Flight.Application.Interfaces;
using Aero.Flight.Application.OpsFlights.Commands;
using Aero.Flight.Contracts.Requests.Flights;
using Aero.Flight.Contracts.Responses.Flights;
using Aero.Flight.Domain.Metadatas;
using Aero.Flight.Domain.Ops;
using Aero.Flight.Domain.Rules;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Aero.Flight.Application.OpsFlights.Csv;

public sealed record FlightCsvImportResult(string? ErrorCode, string? ErrorMessage, FlightCsvImportReport? Report);

public interface IFlightCsvImportService
{
    Task<FlightCsvImportResult> ImportAsync(byte[] file, bool dryRun, bool allowErrors, CancellationToken ct);
}

public sealed class FlightCsvImportService(
    IFlightDbContext db, IFlightCreationService creation,
    IValidator<ArrivalCreateRequest> arrivalValidator, IValidator<DepartureCreateRequest> departureValidator,
    ILogger<FlightCsvImportService> logger)
    : IFlightCsvImportService
{
    private const string _ok = "ok";
    private const string _warning = "warning";
    private const string _error = "error";

    private sealed class RowState(int line)
    {
        public int Line { get; } = line;
        public FlightCsvRow? Row { get; set; }
        public List<string> Errors { get; } = [];
        public List<string> Warnings { get; } = [];
        public long? FlightId { get; set; }
        public string? Flight { get; set; }
        public ArrivalFlightCreationInput? Arrival { get; set; }
        public DepartureFlightCreationInput? Departure { get; set; }
    }

    public async Task<FlightCsvImportResult> ImportAsync(byte[] file, bool dryRun, bool allowErrors, CancellationToken ct)
    {
        CsvTable table;
        try
        {
            table = CsvReader.Read(file);
        }
        catch (CsvFormatException ex)
        {
            return new FlightCsvImportResult(ex.Code, ex.Message, null);
        }

        var columns = FlightCsvColumns.Resolve(table.Headers);
        if (columns.Missing.Count > 0)
            return new FlightCsvImportResult("CSV_MISSING_COLUMNS", $"Required column(s) missing: {string.Join(", ", columns.Missing)}.", null);
        if (table.Rows.Count == 0)
            return new FlightCsvImportResult("CSV_NO_ROWS", "The file has a header but no flights.", null);

        var states = new List<RowState>();
        foreach (var record in table.Rows)
        {
            var mapped = FlightCsvRowMapper.Map(columns, record);
            var state = new RowState(record.Line) { Row = mapped.Row };
            state.Errors.AddRange(mapped.Errors);
            states.Add(state);
        }

        var day = await FlightDay.LoadAsync(db, ct);
        var lookups = await LoadLookupsAsync(states, ct);
        foreach (var state in states.Where(s => s.Row is not null))
            Prepare(state, lookups, day);

        MarkDuplicatesInFile(states, day);
        await CreateAsync(states, dryRun, allowErrors, ct);

        var fileWarnings = columns.Ignored.Select(c => $"Column \"{c}\" is not used and was ignored.").ToList();
        return new FlightCsvImportResult(null, null, BuildReport(states, dryRun, allowErrors, fileWarnings));
    }

    private void Prepare(RowState state, Lookups lookups, FlightDay day)
    {
        var row = state.Row!;
        var airline = lookups.Airlines.Resolve(row.Airline);
        if (airline.Error is not null) state.Errors.Add($"Airline: {airline.Error}");
        var other = lookups.Airports.Resolve(row.OtherAirport);
        if (other.Error is not null) state.Errors.Add($"Airport: {other.Error}");
        var via = row.ViaAirport is null ? default : lookups.Airports.Resolve(row.ViaAirport);
        if (via.Error is not null) state.Errors.Add($"Previous/next airport: {via.Error}");

        string? registration = null, aircraftType = null, flightType = null, terminal = null;
        if (row.Registration is not null)
        {
            registration = row.Registration.ToUpperInvariant();
            if (!lookups.Registrations.Contains(registration))
                state.Errors.Add($"Registration \"{row.Registration}\" is not in the aircraft registry.");
        }
        if (row.AircraftType is not null)
        {
            aircraftType = row.AircraftType.ToUpperInvariant();
            if (!lookups.AircraftTypes.Contains(aircraftType))
                state.Errors.Add($"Aircraft type \"{row.AircraftType}\" does not exist.");
        }
        if (row.FlightType is not null)
        {
            flightType = row.FlightType.ToUpperInvariant();
            if (!lookups.FlightTypes.Contains(flightType))
                state.Errors.Add($"Flight type \"{row.FlightType}\" does not exist.");
        }
        if (row.Terminal is not null)
        {
            terminal = row.Terminal.ToUpperInvariant();
            if (!lookups.Terminals.Contains(terminal))
                state.Errors.Add($"Terminal \"{row.Terminal}\" does not exist.");
        }

        var number = row.FlightNumber;
        if (number.All(char.IsDigit) && airline.Iata is { } iata)
        {
            number = iata + " " + number;
            state.Warnings.Add($"Flight number completed to \"{number}\".");
        }

        if (!TryToOffset(row.Scheduled, day, out var scheduled))
            state.Errors.Add($"{row.Scheduled:yyyy-MM-dd HH:mm} does not exist in the airport's time zone (clock change).");
        DateTimeOffset? estimated = null;
        if (row.Estimated is { } e)
        {
            if (TryToOffset(e, day, out var offset)) estimated = offset;
            else state.Errors.Add($"{e:yyyy-MM-dd HH:mm} does not exist in the airport's time zone (clock change).");
        }

        if (state.Errors.Count > 0)
            return;

        if (row.IsArrival)
        {
            var request = new ArrivalCreateRequest(airline.Id!, number, scheduled, other.Id!, flightType, null, null,
                registration, aircraftType, terminal, null, row.Remarks, null, null, via.Id);
            AddValidation(state, arrivalValidator.Validate(request));
            state.Arrival = new ArrivalFlightCreationInput(request.AirlineCode, request.FlightNumber, request.Sta, request.OriginAirportCode,
                request.PreviousAirportCode, request.FlightTypeCode, AircraftCode: request.AircraftCode, AircraftTypeCode: request.AircraftTypeCode,
                TerminalCode: request.TerminalCode, Comment: request.Comment, Estimated: estimated);
        }
        else
        {
            var request = new DepartureCreateRequest(airline.Id!, number, scheduled, other.Id!, flightType, null, null,
                registration, aircraftType, terminal, null, row.Remarks, null, null, via.Id);
            AddValidation(state, departureValidator.Validate(request));
            state.Departure = new DepartureFlightCreationInput(request.AirlineCode, request.FlightNumber, request.Std, request.DestinationAirportCode,
                request.NextAirportCode, request.FlightTypeCode, AircraftCode: request.AircraftCode, AircraftTypeCode: request.AircraftTypeCode,
                TerminalCode: request.TerminalCode, Comment: request.Comment, Estimated: estimated);
        }
        state.Flight = FlightNumberFormat.Normalize(number);
    }

    private static void AddValidation(RowState state, FluentValidation.Results.ValidationResult result)
    {
        foreach (var failure in result.Errors)
            state.Errors.Add(failure.ErrorMessage);
    }

    private static bool TryToOffset(DateTime local, FlightDay day, out DateTimeOffset result)
    {
        result = default;
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (day.Zone.IsInvalidTime(unspecified))
            return false;
        result = new DateTimeOffset(unspecified, day.Zone.GetUtcOffset(unspecified)).ToUniversalTime();
        return true;
    }

    private static void MarkDuplicatesInFile(List<RowState> states, FlightDay day)
    {
        var first = new Dictionary<(bool, string, DateOnly), int>();
        foreach (var state in states.Where(s => s.Errors.Count == 0 && s.Flight is not null))
        {
            var row = state.Row!;
            var scheduled = state.Arrival?.Sta ?? state.Departure!.Std;
            var key = (row.IsArrival, FlightDay.NumberKey(state.Flight!), day.Of(scheduled));
            if (first.TryGetValue(key, out var line))
                state.Errors.Add($"Duplicate of line {line} in this file: the same flight number on the same day.");
            else
                first[key] = state.Line;
        }
    }

    private async Task CreateAsync(List<RowState> states, bool dryRun, bool allowErrors, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            foreach (var state in states.Where(s => s.Errors.Count == 0))
                await CreateRowAsync(tx, state, ct);

            var anyError = states.Any(s => s.Errors.Count > 0);
            if (dryRun || (anyError && !allowErrors))
            {
                await tx.RollbackAsync(ct);
                foreach (var state in states) state.FlightId = null;
            }
            else
            {
                await tx.CommitAsync(ct);
            }
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task CreateRowAsync(IDbContextTransaction tx, RowState state, CancellationToken ct)
    {
        const string savepoint = "csv_row";
        await tx.CreateSavepointAsync(savepoint, ct);
        try
        {
            if (state.Arrival is { } arrival)
            {
                var (outcome, flight) = await creation.CreateArrivalAsync(arrival, ct);
                Apply(state, outcome, flight?.Id);
            }
            else
            {
                var (outcome, flight) = await creation.CreateDepartureAsync(state.Departure!, ct);
                Apply(state, outcome, flight?.Id);
            }
            if (state.Errors.Count == 0)
            {
                await tx.ReleaseSavepointAsync(savepoint, ct);
                return;
            }
        }
        catch (Exception ex) when (ex is RuleValidationException or MissingRouteAirportException or BilledFlightException
            or DbUpdateException or InvalidOperationException or ArgumentException)
        {
            logger.LogWarning(ex, "CSV import: line {Line} could not be created.", state.Line);
            state.Errors.Add(ex is DbUpdateException ? "The flight could not be saved." : ex.Message);
        }

        await tx.RollbackToSavepointAsync(savepoint, ct);
        foreach (var entry in db.ChangeTracker.Entries().Where(e => e.State != EntityState.Unchanged).ToList())
            entry.State = EntityState.Detached;
    }

    private static void Apply(RowState state, CreateFlightOutcome outcome, long? id)
    {
        if (outcome == CreateFlightOutcome.DuplicateFlight)
            state.Errors.Add("A flight with this number already exists on that day (cancelled flights count too).");
        else
            state.FlightId = id;
    }

    private static FlightCsvImportReport BuildReport(List<RowState> states, bool dryRun, bool allowErrors, List<string> fileWarnings)
    {
        var errorRows = states.Count(s => s.Errors.Count > 0);
        var imported = !dryRun && (errorRows == 0 || allowErrors);
        var rows = states.Select(s =>
        {
            if (s.Errors.Count > 0)
                return new FlightCsvImportRowResult(s.Line, _error, string.Join(" ", s.Errors), null, s.Flight);
            var status = s.Warnings.Count > 0 ? _warning : _ok;
            var message = s.Warnings.Count > 0 ? string.Join(" ", s.Warnings) : (imported ? "Created." : "Valid.");
            return new FlightCsvImportRowResult(s.Line, status, message, imported ? s.FlightId : null, s.Flight);
        }).ToList();

        var created = imported ? states.Count(s => s.Errors.Count == 0) : 0;
        var okRows = states.Count - errorRows;
        var summary = dryRun
            ? (errorRows == 0 ? $"All {states.Count} rows are valid. Nothing was saved." : $"{errorRows} of {states.Count} rows have errors. Nothing was saved.")
            : imported
                ? $"{created} flight(s) created" + (errorRows > 0 ? $", {errorRows} row(s) skipped because of errors." : ".")
                : $"Nothing was imported: {errorRows} of {states.Count} rows have errors.";
        return new FlightCsvImportReport(dryRun, allowErrors, imported, states.Count, okRows, errorRows, created, summary, fileWarnings, rows);
    }

    private sealed record Lookups(CodeLookup Airlines, CodeLookup Airports, HashSet<string> Registrations,
        HashSet<string> AircraftTypes, HashSet<string> FlightTypes, HashSet<string> Terminals);

    private readonly record struct Resolved(string? Id, string? Iata, string? Error);

    private sealed class CodeLookup(string name, List<(string Id, string? Iata, string? Icao)> items)
    {
        public Resolved Resolve(string input)
        {
            var code = input.Trim().ToUpperInvariant();
            foreach (var level in new Func<(string Id, string? Iata, string? Icao), string?>[] { i => i.Id, i => i.Iata, i => i.Icao })
            {
                var hits = items.Where(i => string.Equals(level(i), code, StringComparison.OrdinalIgnoreCase)).ToList();
                if (hits.Count == 1) return new Resolved(hits[0].Id, hits[0].Iata, null);
                if (hits.Count > 1) return new Resolved(null, null, $"\"{input}\" matches more than one {name}; use the other code.");
            }
            return new Resolved(null, null, $"\"{input}\" is not a known {name} (IATA or ICAO code).");
        }
    }

    private async Task<Lookups> LoadLookupsAsync(List<RowState> states, CancellationToken ct)
    {
        var rows = states.Where(s => s.Row is not null).Select(s => s.Row!).ToList();
        static List<string> Codes(IEnumerable<string?> values) =>
            [.. values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim().ToUpperInvariant()).Distinct()];

        var airlineCodes = Codes(rows.Select(r => r.Airline));
        var airlines = await db.Query<Airline>()
            .Where(a => airlineCodes.Contains(a.Id) || airlineCodes.Contains(a.IataCode) || (a.IcaoCode != null && airlineCodes.Contains(a.IcaoCode)))
            .Select(a => new { a.Id, a.IataCode, a.IcaoCode }).ToListAsync(ct);

        var airportCodes = Codes(rows.Select(r => r.OtherAirport).Concat(rows.Select(r => r.ViaAirport)));
        var airports = await db.Query<Airport>()
            .Where(a => airportCodes.Contains(a.Id) || (a.IataCode != null && airportCodes.Contains(a.IataCode)) || (a.IcaoCode != null && airportCodes.Contains(a.IcaoCode)))
            .Select(a => new { a.Id, a.IataCode, a.IcaoCode }).ToListAsync(ct);

        var registrationCodes = Codes(rows.Select(r => r.Registration));
        var registrations = await db.Query<Aircraft>().Where(a => registrationCodes.Contains(a.Id)).Select(a => a.Id).ToListAsync(ct);
        var typeCodes = Codes(rows.Select(r => r.AircraftType));
        var types = await db.Query<AircraftType>().Where(a => typeCodes.Contains(a.Id)).Select(a => a.Id).ToListAsync(ct);
        var flightTypeCodes = Codes(rows.Select(r => r.FlightType));
        var flightTypes = await db.Query<FlightType>().Where(t => flightTypeCodes.Contains(t.Code)).Select(t => t.Code).ToListAsync(ct);
        var terminalCodes = Codes(rows.Select(r => r.Terminal));
        var terminals = await db.Query<Terminal>().Where(t => terminalCodes.Contains(t.Id)).Select(t => t.Id).ToListAsync(ct);

        return new Lookups(
            new CodeLookup("airline", [.. airlines.Select(a => (a.Id, (string?)a.IataCode, a.IcaoCode))]),
            new CodeLookup("airport", [.. airports.Select(a => (a.Id, a.IataCode, a.IcaoCode))]),
            [.. registrations], [.. types], [.. flightTypes], [.. terminals]);
    }
}
