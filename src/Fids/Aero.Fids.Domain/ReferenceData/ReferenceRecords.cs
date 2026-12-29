namespace Aero.Fids.Domain.ReferenceData;

// Reference data FIDS reads from the Flight API. Property names match the Flight metadata responses,
// so the API lists and the RabbitMQ change messages deserialize straight into these.
public sealed record AirportInfo(string Code, string? IataCode, string? IcaoCode, string? Name, string? DisplayName, string? CountryCode);

public sealed record AirlineInfo(string Code, string? IataCode, string? IcaoCode, string? Name, string? DisplayName);

public sealed record CountryInfo(string Code, string Name);

// Category is the IATA service type category (P is passenger). Flight's own list has none yet; it is null until Flight sends it.
public sealed record FlightTypeInfo(string Code, string? Description, string? DisplayCode = null, string? Category = null);

// A check-in class of Flight's `checkinclasses` list. FIDS keeps the active rows only, in SortOrder; exactly one row is the default.
public sealed record CheckinClassInfo(string Code, string? Description, bool IsDefault = false, int SortOrder = 0, bool IsActive = true);

public sealed record TerminalInfo(string Code, string? Description);

public sealed record ResourceInfo(string Code, string? TerminalCode, string? Description);

// The Flight metadata entity names, as they appear in MetadataDataChanged.Entity.
public static class ReferenceEntities
{
    public const string Airport = "Airport";
    public const string Airline = "Airline";
    public const string Country = "Country";
    public const string FlightType = "FlightType";
    public const string CheckinClass = "CheckinClass";
    public const string Terminal = "Terminal";
    public const string Gate = "Gate";
    public const string Counter = "Counter";
    public const string ArrivalBelt = "ArrivalBelt";
    public const string DepartureBelt = "DepartureBelt";
    public const string ParkPosition = "ParkPosition";

    public static readonly IReadOnlyList<string> All =
        [Airport, Airline, Country, FlightType, CheckinClass, Terminal, Gate, Counter, ArrivalBelt, DepartureBelt, ParkPosition];

    // Entities whose names appear on flights; a change to one of them changes what boards show.
    public static bool NamesFlights(string entity) => entity is Airport or Airline or Country;
}
