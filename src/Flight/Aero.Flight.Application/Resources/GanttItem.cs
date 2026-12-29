namespace Aero.Flight.Application.Resources;

public sealed record GanttItem(
    long Id,
    long FlightId,
    string ResourceType,
    string ResourceCode,
    DateTimeOffset Start,
    DateTimeOffset End,
    string FlightDisplay,
    string Direction,
    string? State = null,
    string? Color = null,
    bool Billed = false,
    IReadOnlyList<Aero.Flight.Contracts.Responses.Flights.ResourceConflictResponse>? Conflicts = null);
