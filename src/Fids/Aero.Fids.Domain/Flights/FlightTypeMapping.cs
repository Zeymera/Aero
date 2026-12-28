namespace Aero.Fids.Domain.Flights;

/// <summary>IATA service type categories as Flight lists them (code, name, category). P is passenger.</summary>
public static class FlightTypeCategories
{
    public const string Passenger = "P";
}

/// <summary>The flight types FIDS asks Flight for when nothing else is known: the passenger types C and J.</summary>
public static class FlightTypeDefaults
{
    /// <summary>The type Flight itself uses for a flight without one: the last resort when no flight type is requested.</summary>
    public const string Fallback = "J";

    public static readonly IReadOnlyList<(string Code, string Name, string Category)> Passenger =
    [
        ("C", "Charter Passenger", FlightTypeCategories.Passenger),
        ("J", "Scheduled Passenger", FlightTypeCategories.Passenger),
    ];
}

/// <summary>
/// A tenant's choice about one flight type: whether FIDS requests its flights from Flight. A flight type without a row
/// is requested when its category is P (passenger), so a type Flight adds later needs no setup.
/// </summary>
public sealed class FlightTypeMapping
{
    public long Id { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string? Name { get; private set; }
    public string? Category { get; private set; }
    public bool Requested { get; private set; }

    private FlightTypeMapping() { }

    public static FlightTypeMapping Create(string code, string? name, string? category, bool requested) => new()
    {
        Code = code,
        Name = name,
        Category = category,
        Requested = requested,
    };

    public void Update(string? name, string? category, bool requested)
    {
        Name = name;
        Category = category;
        Requested = requested;
    }
}
