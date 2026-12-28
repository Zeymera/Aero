using System.Globalization;

namespace Aero.Flight.Application.OpsFlights.Csv;

public sealed class FlightCsvColumns
{
    public const string Direction = "direction";
    public const string Airline = "airline";
    public const string FlightNumber = "flight_number";
    public const string Scheduled = "scheduled";
    public const string Date = "date";
    public const string OtherAirport = "other_airport";
    public const string Registration = "registration";
    public const string AircraftType = "aircraft_type";
    public const string FlightType = "flight_type";
    public const string Estimated = "estimated";
    public const string ViaAirport = "via_airport";
    public const string Terminal = "terminal";
    public const string Remarks = "remarks";

    public static readonly string[] Template = [Direction, Airline, FlightNumber, Scheduled, OtherAirport];

    private static readonly Dictionary<string, string> _aliases = BuildAliases();

    private readonly Dictionary<string, int> _index;

    private FlightCsvColumns(Dictionary<string, int> index, IReadOnlyList<string> ignored)
    {
        _index = index;
        Ignored = ignored;
    }

    public IReadOnlyList<string> Ignored { get; }

    public IReadOnlyList<string> Missing
    {
        get
        {
            var missing = new List<string>();
            if (!_index.ContainsKey(Direction)) missing.Add(Direction);
            if (!_index.ContainsKey(Airline)) missing.Add("airline (airline code)");
            if (!_index.ContainsKey(FlightNumber)) missing.Add(FlightNumber);
            if (!_index.ContainsKey(Scheduled)) missing.Add("scheduled (date and time in local time)");
            if (!_index.ContainsKey(OtherAirport)) missing.Add("other_airport (origin or destination)");
            return missing;
        }
    }

    public static FlightCsvColumns Resolve(IReadOnlyList<string> headers)
    {
        var index = new Dictionary<string, int>();
        var ignored = new List<string>();
        for (var i = 0; i < headers.Count; i++)
        {
            var key = Normalize(headers[i]);
            if (_aliases.TryGetValue(key, out var column) && index.TryAdd(column, i))
                continue;
            if (headers[i].Length > 0)
                ignored.Add(headers[i]);
        }
        return new FlightCsvColumns(index, ignored);
    }

    public string Get(string column, IReadOnlyList<string> cells) =>
        _index.TryGetValue(column, out var i) && i < cells.Count ? cells[i].Trim() : string.Empty;

    public bool Has(string column) => _index.ContainsKey(column);

    private static string Normalize(string header) =>
        header.Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');

    private static Dictionary<string, string> BuildAliases()
    {
        var map = new Dictionary<string, string>();
        void Add(string column, params string[] names)
        {
            foreach (var name in names) map[name] = column;
        }
        Add(Direction, "direction", "dir", "arr_dep");
        Add(Airline, "airline", "airline_code", "airlinecode", "carrier");
        Add(FlightNumber, "flight_number", "flightnumber", "flight_no", "flight", "number");
        Add(Scheduled, "scheduled", "scheduled_local", "scheduled_datetime", "datetime", "sta", "std", "sta_std", "scheduled_time", "time");
        Add(Date, "date", "flight_date", "scheduled_date");
        Add(OtherAirport, "other_airport", "airport", "origin", "destination", "origin_destination", "from_to");
        Add(Registration, "registration", "reg", "aircraft_registration");
        Add(AircraftType, "aircraft_type", "aircrafttype", "actype", "ac_type");
        Add(FlightType, "flight_type", "flighttype");
        Add(Estimated, "estimated", "estimated_time", "estimated_local", "eta", "etd", "eta_etd");
        Add(ViaAirport, "via_airport", "previous_airport", "next_airport", "previous_next_airport", "via");
        Add(Terminal, "terminal");
        Add(Remarks, "remarks", "remark", "comment", "comments");
        return map;
    }
}

public sealed record FlightCsvRow(
    int Line, bool IsArrival, string Airline, string FlightNumber, DateTime Scheduled, string OtherAirport,
    string? Registration, string? AircraftType, string? FlightType, DateTime? Estimated, string? ViaAirport,
    string? Terminal, string? Remarks);

public sealed record FlightCsvMapped(int Line, FlightCsvRow? Row, IReadOnlyList<string> Errors);

public static class FlightCsvRowMapper
{
    private static readonly string[] _dateTimeFormats =
    [
        "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss",
        "dd.MM.yyyy HH:mm", "dd.MM.yyyy HH:mm:ss",
    ];

    private static readonly string[] _dateFormats = ["yyyy-MM-dd", "dd.MM.yyyy"];
    private static readonly string[] _timeFormats = ["H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss"];

    public static FlightCsvMapped Map(FlightCsvColumns columns, CsvRecord record)
    {
        var cells = record.Cells;
        var errors = new List<string>();

        var isArrival = ParseDirection(columns.Get(FlightCsvColumns.Direction, cells), errors);
        var airline = Required(columns.Get(FlightCsvColumns.Airline, cells), "airline code", errors);
        var number = Required(columns.Get(FlightCsvColumns.FlightNumber, cells), "flight number", errors);
        var other = Required(columns.Get(FlightCsvColumns.OtherAirport, cells), "other airport", errors);

        var date = ParseDate(columns.Get(FlightCsvColumns.Date, cells), errors);
        var scheduled = ParseScheduled(columns.Get(FlightCsvColumns.Scheduled, cells), date, "scheduled time", errors);

        DateTime? estimated = null;
        var estimatedText = columns.Get(FlightCsvColumns.Estimated, cells);
        if (estimatedText.Length > 0)
        {
            estimated = ParseEstimated(estimatedText, scheduled, errors);
        }

        if (errors.Count > 0 || scheduled is null)
            return new FlightCsvMapped(record.Line, null, errors);

        return new FlightCsvMapped(record.Line, new FlightCsvRow(
            record.Line, isArrival!.Value, airline, number, scheduled.Value, other,
            Blank(columns.Get(FlightCsvColumns.Registration, cells)),
            Blank(columns.Get(FlightCsvColumns.AircraftType, cells)),
            Blank(columns.Get(FlightCsvColumns.FlightType, cells)),
            estimated,
            Blank(columns.Get(FlightCsvColumns.ViaAirport, cells)),
            Blank(columns.Get(FlightCsvColumns.Terminal, cells)),
            Blank(columns.Get(FlightCsvColumns.Remarks, cells))), errors);
    }

    public static bool? ParseDirection(string value, List<string> errors)
    {
        switch (value.Trim().ToUpperInvariant())
        {
            case "A" or "ARR" or "ARRIVAL":
                return true;
            case "D" or "DEP" or "DEPARTURE":
                return false;
            default:
                errors.Add(value.Length == 0 ? "Direction is missing (A or D)." : $"Direction \"{value}\" is not A, D, ARR or DEP.");
                return null;
        }
    }

    public static DateTime? ParseScheduled(string value, DateOnly? date, string name, List<string> errors)
    {
        if (value.Length == 0)
        {
            errors.Add($"The {name} is missing.");
            return null;
        }
        if (TryDateTime(value, out var full))
            return full;
        if (TryTime(value, out var time))
        {
            if (date is { } d)
                return d.ToDateTime(time);
            errors.Add($"The {name} \"{value}\" has no date: use yyyy-MM-dd HH:mm or add a date column.");
            return null;
        }
        errors.Add($"The {name} \"{value}\" is not a date and time (yyyy-MM-dd HH:mm or dd.MM.yyyy HH:mm).");
        return null;
    }

    private static DateTime? ParseEstimated(string value, DateTime? scheduled, List<string> errors)
    {
        if (TryDateTime(value, out var full))
            return full;
        if (scheduled is { } s && TryTime(value, out var time))
        {
            var estimated = DateOnly.FromDateTime(s).ToDateTime(time);
            return estimated < s.AddHours(-12) ? estimated.AddDays(1) : estimated;
        }
        errors.Add($"The estimated time \"{value}\" is not a date and time (yyyy-MM-dd HH:mm or dd.MM.yyyy HH:mm).");
        return null;
    }

    private static DateOnly? ParseDate(string value, List<string> errors)
    {
        if (value.Length == 0)
            return null;
        if (DateOnly.TryParseExact(value, _dateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return date;
        errors.Add($"The date \"{value}\" is not yyyy-MM-dd or dd.MM.yyyy.");
        return null;
    }

    private static bool TryDateTime(string value, out DateTime result) =>
        DateTime.TryParseExact(value, _dateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out result);

    private static bool TryTime(string value, out TimeOnly result) =>
        TimeOnly.TryParseExact(value, _timeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out result);

    private static string Required(string value, string name, List<string> errors)
    {
        if (value.Length == 0)
            errors.Add($"The {name} is missing.");
        return value;
    }

    private static string? Blank(string value) => value.Length == 0 ? null : value;
}
