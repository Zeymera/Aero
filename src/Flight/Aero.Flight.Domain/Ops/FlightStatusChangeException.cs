namespace Aero.Flight.Domain.Ops;

// The message names the allowed next statuses.
public sealed class FlightStatusChangeException(string message) : InvalidOperationException(message);
