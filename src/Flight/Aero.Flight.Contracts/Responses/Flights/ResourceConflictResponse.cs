namespace Aero.Flight.Contracts.Responses.Flights;

public sealed record ResourceConflictResponse(string FlightDisplay, string Direction, DateTimeOffset Start, DateTimeOffset End);
