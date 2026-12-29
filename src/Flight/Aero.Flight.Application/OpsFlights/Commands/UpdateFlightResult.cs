using Aero.Flight.Contracts.Responses.Flights;

namespace Aero.Flight.Application.OpsFlights.Commands;

public enum UpdateFlightOutcome { Updated, NotFound, DuplicateFlight, UnknownAirline, InvalidTimes }

public sealed record UpdateFlightResult(UpdateFlightOutcome Outcome, FlightResponse? Flight, string? Message = null);
