namespace Aero.Fids.Domain.Flights;

public sealed record MergedFlightRow(
    long? ArrivalId,
    long? DepartureId,
    string FlightCode,
    string? ArrivalAirlineCode,
    string? ArrivalFlightNumber,
    string? DepartureAirlineCode,
    string? DepartureFlightNumber,
    DateOnly FlightDate,
    string? ArrivalStatus,
    string? DepartureStatus,
    DateTimeOffset? Sta,
    DateTimeOffset? Eta,
    DateTimeOffset? Std,
    DateTimeOffset? Etd,
    string? Registration,
    string? OriginAirportCode,
    string? DestinationAirportCode,
    string? ArrivalGates,
    string? DepartureGates,
    string? ArrivalTerminalCode,
    string? DepartureTerminalCode,
    string? ArrivalAircraftTypeCode,
    string? DepartureAircraftTypeCode,
    string? ArrivalBaggageBelts,
    string? DepartureCounters,
    string? ArrivalParkPositions,
    string? DepartureParkPositions,
    string? PreviousAirportCode = null,
    string? NextAirportCode = null,
    IReadOnlyList<MergedCodeShare>? ArrivalCodeShares = null,
    IReadOnlyList<MergedCodeShare>? DepartureCodeShares = null,
    string? DepartureBaggageBelts = null,
    IReadOnlyList<MergedCounterAllocation>? DepartureCounterAllocations = null,
    string? ArrivalFlightTypeCode = null,
    string? DepartureFlightTypeCode = null,
    DateTimeOffset? ArrivalOnBlock = null,
    DateTimeOffset? DepartureTakeOff = null);

public sealed record MergedCodeShare(string AirlineCode, string FlightNumber);

// One counter allocation of the departure: its code and the check-in class set on it (null when none; matched to the checkinclasses list by code).
public sealed record MergedCounterAllocation(string Code, string? CheckinClassCode);
